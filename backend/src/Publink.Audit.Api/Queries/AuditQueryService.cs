using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Publink.Audit.Api.Data;
using Publink.Audit.Api.Domain;
using Publink.Audit.Api.Export;

namespace Publink.Audit.Api.Queries;

public interface IAuditQueryService
{
    Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(CancellationToken ct);
    Task<AuditOperationsResponse> GetOperationsAsync(OperationsQueryParams query, CancellationToken ct);
    Task<AuditedDocumentsResponse> GetAuditedDocumentsAsync(OperationsQueryParams query, CancellationToken ct);
    Task<DocumentTimelineResponse?> GetDocumentTimelineAsync(Guid organizationId, Guid documentId, string category, CancellationToken ct);
    Task<(CsvExportMetadata Metadata, IReadOnlyList<CsvExportRow> Rows)?> GetExportDataAsync(
        OperationsQueryParams query,
        Guid? documentId,
        CancellationToken ct);
}

public sealed class AuditQueryService(AuditReadDbContext db, ITenantContext tenantContext) : IAuditQueryService
{
    private const int SqlInChunkSize = 500;
    private const int TimelineMaxEvents = 1_000;
    private const int ExportMaxOperations = 5_000;
    private const int ExportMaxRows = 25_000;
    private static readonly CultureInfo PlCulture = new("pl-PL");

    private static readonly int[] ExcludedDictionaryEntityTypes =
    [
        (int)RawEntityType.Tag,
        (int)RawEntityType.TagAssignment,
        (int)RawEntityType.TagRelation,
        (int)RawEntityType.ApprovalFlow,
        (int)RawEntityType.DocumentTemplate
    ];

    public async Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(CancellationToken ct)
    {
        var orgStats = await db.AuditLogs
            .IgnoreQueryFilters()
            .Where(a => a.OrganizationId != null
                && a.Type != (int)RawAuditType.Unknown
                && !ExcludedDictionaryEntityTypes.Contains(a.EntityType)
                && !(a.EntityType == (int)RawEntityType.Unknown && a.ParentId == null))
            .GroupBy(a => a.OrganizationId!.Value)
            .Select(g => new
            {
                OrganizationId = g.Key,
                Count = g.Count(),
                Earliest = g.Min(x => x.CreatedDate),
                Latest = g.Max(x => x.CreatedDate)
            })
            .OrderByDescending(x => x.Count)
            .ToListAsync(ct);

        var settings = await db.OrganizationSettings
            .IgnoreQueryFilters()
            .Where(s => s.BuyerName != null && s.BuyerName != "")
            .Select(s => new { s.OrganizationId, s.BuyerName })
            .ToListAsync(ct);

        var nameMap = settings
            .GroupBy(s => s.OrganizationId)
            .ToDictionary(g => g.Key, g => g.First().BuyerName!.Trim());

        return orgStats.Select(o =>
        {
            var hasName = nameMap.TryGetValue(o.OrganizationId, out var name) && !string.IsNullOrWhiteSpace(name);
            var displayName = hasName
                ? name!
                : $"Organizacja {o.OrganizationId.ToString("N")[..8]}…";

            return new OrganizationDto(
                o.OrganizationId,
                displayName,
                hasName,
                o.Count,
                WarsawTime.ToPolishTime(o.Earliest),
                WarsawTime.ToPolishTime(o.Latest));
        }).ToList();
    }

    public async Task<AuditOperationsResponse> GetOperationsAsync(OperationsQueryParams query, CancellationToken ct)
    {
        tenantContext.SetOrganization(query.OrganizationId);

        // Sequential queries (MultipleActiveResultSets=False)
        var docs = await LoadOrganizationDocumentsAsync(query.OrganizationId, ct);
        var contractors = await LoadOrganizationContractorsAsync(query.OrganizationId, ct);
        var stage1 = await LoadStage1OperationsAsync(query, docs, contractors, ct);

        var totalCount = stage1.FilteredByCategory.Count;
        var pageGroups = stage1.FilteredByCategory
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        var items = await HydrateOperationDtosAsync(query.OrganizationId, pageGroups, docs, contractors, ct);

        return new AuditOperationsResponse(
            query.OrganizationId,
            WarsawTime.TimeZoneName,
            query.Page,
            query.PageSize,
            totalCount,
            stage1.Kpi,
            stage1.CategoryCounts,
            items);
    }

    public async Task<AuditedDocumentsResponse> GetAuditedDocumentsAsync(OperationsQueryParams query, CancellationToken ct)
    {
        tenantContext.SetOrganization(query.OrganizationId);

        var docs = await LoadOrganizationDocumentsAsync(query.OrganizationId, ct);
        var contractors = await LoadOrganizationContractorsAsync(query.OrganizationId, ct);
        var stage1 = await LoadStage1OperationsAsync(query, docs, contractors, ct);

        var annexCountByContract = docs.Values
            .Where(d => d.DocumentType == 2 && d.ParentId.HasValue)
            .GroupBy(d => d.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var docGroups = stage1.FilteredByCategory
            .Where(g => g.RootDocumentId.HasValue)
            .GroupBy(g => g.RootDocumentId!.Value)
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.MaxCreatedDate).ThenByDescending(x => x.MaxId).First();
                return new
                {
                    DocId = g.Key,
                    OperationsCount = g.Count(),
                    DeletionsCount = g.Count(x => x.HasDeletion),
                    FinancialChangesCount = g.Count(x => x.HasFinancial),
                    LastChangedAt = latest.MaxCreatedDate,
                    LastActorEmail = latest.LastActorEmail
                };
            })
            .OrderByDescending(x => x.LastChangedAt)
            .ThenByDescending(x => x.OperationsCount)
            .ToList();

        var totalCount = docGroups.Count;
        var pageItems = docGroups
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(g =>
            {
                docs.TryGetValue(g.DocId, out var doc);
                var contractorName = doc?.ContractorId is Guid cId && contractors.TryGetValue(cId, out var cn) ? cn : null;
                var number = ResolveDocumentDisplayNumber(doc);
                var title = ResolveDocumentDisplayTitle(doc, contractorName);
                var isDeleted = doc is null || doc.DeletedDate.HasValue;
                var statusCode = isDeleted ? DocumentStatusCode.Deleted : DocumentStatusCode.Active;
                var statusLabel = isDeleted ? "Usunięta" : "Aktywna";
                var grossFormatted = doc?.ContractGrossValue is decimal v ? AuditDomainRules.FormatMoney(v) : null;

                return new AuditedDocumentRowDto(
                    g.DocId,
                    AuditObjectTypes.Contract,
                    number,
                    title,
                    contractorName,
                    grossFormatted,
                    statusCode,
                    statusLabel,
                    isDeleted,
                    g.OperationsCount,
                    g.DeletionsCount,
                    g.FinancialChangesCount,
                    annexCountByContract.GetValueOrDefault(g.DocId, 0),
                    WarsawTime.ToPolishTime(g.LastChangedAt),
                    AuditDomainRules.FormatActorDisplayName(g.LastActorEmail));
            })
            .ToList();

        return new AuditedDocumentsResponse(
            query.OrganizationId,
            WarsawTime.TimeZoneName,
            query.Page,
            query.PageSize,
            totalCount,
            pageItems);
    }

    public async Task<DocumentTimelineResponse?> GetDocumentTimelineAsync(
        Guid organizationId,
        Guid documentId,
        string category,
        CancellationToken ct)
    {
        tenantContext.SetOrganization(organizationId);

        var docs = await LoadOrganizationDocumentsAsync(organizationId, ct);
        var contractors = await LoadOrganizationContractorsAsync(organizationId, ct);

        // If caller passed an Annex ID, resolve to parent Contract
        var rootContractId = documentId;
        if (docs.TryGetValue(documentId, out var requestedDoc)
            && requestedDoc.DocumentType == 2
            && requestedDoc.ParentId.HasValue
            && docs.ContainsKey(requestedDoc.ParentId.Value))
        {
            rootContractId = requestedDoc.ParentId.Value;
        }

        docs.TryGetValue(rootContractId, out var contractDoc);

        // All annexes belonging to this contract (2-hop!)
        var annexDocs = docs.Values
            .Where(d => d.ParentId == rootContractId)
            .ToDictionary(d => d.Id, d => d);
        var annexIds = annexDocs.Keys.ToList();

        // Chunked query to avoid SQL Server 2100-parameter limit for large annex lists
        var relatedLogsById = new Dictionary<int, AuditLogEntity>();

        var directLogs = await db.AuditLogs
            .Where(a => a.OrganizationId == organizationId
                && a.Type != (int)RawAuditType.Unknown
                && !ExcludedDictionaryEntityTypes.Contains(a.EntityType)
                && !(a.EntityType == (int)RawEntityType.Unknown && a.ParentId == null)
                && (a.EntityId == rootContractId || a.ParentId == rootContractId))
            .ToListAsync(ct);

        foreach (var r in directLogs) relatedLogsById[r.Id] = r;

        foreach (var annexChunk in annexIds.Chunk(SqlInChunkSize))
        {
            var ids = annexChunk.ToList();
            var annexLogs = await db.AuditLogs
                .Where(a => a.OrganizationId == organizationId
                    && a.Type != (int)RawAuditType.Unknown
                    && !ExcludedDictionaryEntityTypes.Contains(a.EntityType)
                    && !(a.EntityType == (int)RawEntityType.Unknown && a.ParentId == null)
                    && ((a.EntityId != null && ids.Contains(a.EntityId.Value))
                        || (a.ParentId != null && ids.Contains(a.ParentId.Value))))
                .ToListAsync(ct);

            foreach (var r in annexLogs) relatedLogsById[r.Id] = r;
        }

        var relatedLogs = relatedLogsById.Values
            .OrderBy(a => a.CreatedDate)
            .ThenBy(a => a.Id)
            .ToList();

        if (contractDoc is null && relatedLogs.Count == 0)
            return null;

        var docNumberMap = BuildDocumentNumberMap(docs);

        // Deterministic chronological grouping (occurredAt ASC, correlationId ASC)
        var grouped = relatedLogs
            .GroupBy(a => ResolveCorrelationId(a.CorrelationId, a.Id))
            .OrderBy(g => g.Min(x => x.CreatedDate))
            .ThenBy(g => g.Key)
            .ToList();

        var allTimelineEvents = new List<TimelineEventDto>(grouped.Count);

        foreach (var grp in grouped)
        {
            var orderedRows = grp.OrderBy(x => x.Id).ToList();
            var primaryRow = SelectPrimaryRow(orderedRows);
            var occurredAt = WarsawTime.ToPolishTime(orderedRows.Min(x => x.CreatedDate));
            var isSystem = AuditDomainRules.IsSystemActor(primaryRow.UserEmail);
            var actor = new AuditActorDto(AuditDomainRules.FormatActorDisplayName(primaryRow.UserEmail), isSystem);

            var allCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allChanges = new List<AuditFieldChangeDto>();
            var anyViaAnnex = false;
            AuditAction? dominantAction = null;
            AuditLogEntity? dominantActionRow = null;
            string? objectDisplayName = null;

            foreach (var row in orderedRows)
            {
                var isViaAnnex = IsRowViaAnnex(row, rootContractId, annexDocs);
                if (isViaAnnex) anyViaAnnex = true;

                var (rowAction, _) = AuditDomainRules.ResolveAction(
                    row.Type, row.EntityType, row.AffectedColumns, row.OldValues, row.NewValues);

                var nextDominant = PickDominantAction(dominantAction, rowAction);
                if (dominantAction is null || nextDominant != dominantAction)
                {
                    dominantAction = nextDominant;
                    dominantActionRow = row;
                }

                foreach (var cat in AuditDomainRules.ClassifyCategories(row.EntityType, rowAction, row.AffectedColumns, isViaAnnex))
                    allCategories.Add(cat);

                var rowChanges = AuditDomainRules.ExtractFieldChanges(
                    row.Type, row.EntityType, rowAction, row.AffectedColumns, row.OldValues, row.NewValues,
                    contractors, docNumberMap);

                foreach (var ch in rowChanges)
                    allChanges.Add(new AuditFieldChangeDto(ch.Field, ch.FieldLabel, ch.Before, ch.After));

                if (objectDisplayName is null && row.EntityId.HasValue && annexDocs.TryGetValue(row.EntityId.Value, out var anx))
                {
                    objectDisplayName = !string.IsNullOrWhiteSpace(anx.Number) ? $"Aneks {anx.Number}" : "Aneks";
                }
            }

            var summarySourceRow = dominantActionRow ?? primaryRow;
            var (objType, objLabel) = AuditDomainRules.ResolveObjectType(summarySourceRow.EntityType);
            string? summaryObjDisplay = objLabel;
            if (summarySourceRow.EntityId.HasValue && annexDocs.TryGetValue(summarySourceRow.EntityId.Value, out var sumAnx))
            {
                summaryObjDisplay = !string.IsNullOrWhiteSpace(sumAnx.Number) ? $"Aneks {sumAnx.Number}" : "Aneks";
            }

            var finalAction = dominantAction ?? AuditAction.Modified;
            var finalActionLabel = AuditDomainRules.GetActionLabel(finalAction);
            var indentLevel = anyViaAnnex || primaryRow.EntityType != (int)RawEntityType.ContractHeaderEntity ? 1 : 0;
            var summary = BuildOperationSummary(finalAction, objLabel, summaryObjDisplay, allChanges);

            allTimelineEvents.Add(new TimelineEventDto(
                grp.Key,
                "Contracts",
                "Umowy",
                ConsistencyStatus.Complete,
                null,
                occurredAt,
                actor,
                indentLevel,
                anyViaAnnex,
                objType,
                objLabel,
                objectDisplayName ?? objLabel,
                finalAction,
                finalActionLabel,
                summary,
                allCategories.ToList(),
                allChanges));
        }

        // Category counts calculated BEFORE category filter
        var catCounts = ComputeCategoryCounts(allTimelineEvents.Select(e => e.Categories));

        var filteredEvents = string.Equals(category, AuditCategories.All, StringComparison.OrdinalIgnoreCase)
            ? allTimelineEvents
            : allTimelineEvents.Where(e => e.Categories.Contains(category, StringComparer.OrdinalIgnoreCase)).ToList();

        var truncated = filteredEvents.Count > TimelineMaxEvents;
        if (truncated)
            filteredEvents = filteredEvents.Take(TimelineMaxEvents).ToList();

        var summaryDto = BuildDocumentSummary(rootContractId, contractDoc, contractors, allTimelineEvents.Count, annexDocs.Count);

        return new DocumentTimelineResponse(
            organizationId,
            WarsawTime.TimeZoneName,
            WarsawTime.Now,
            ConsistencyStatus.Complete,
            truncated,
            catCounts,
            summaryDto,
            filteredEvents);
    }

    public async Task<(CsvExportMetadata Metadata, IReadOnlyList<CsvExportRow> Rows)?> GetExportDataAsync(
        OperationsQueryParams query,
        Guid? documentId,
        CancellationToken ct)
    {
        tenantContext.SetOrganization(query.OrganizationId);

        var orgSetting = await db.OrganizationSettings
            .Where(s => s.OrganizationId == query.OrganizationId && s.BuyerName != null && s.BuyerName != "")
            .Select(s => s.BuyerName)
            .FirstOrDefaultAsync(ct);

        var orgName = !string.IsNullOrWhiteSpace(orgSetting)
            ? orgSetting.Trim()
            : $"Organizacja {query.OrganizationId.ToString("N")[..8]}…";

        var generatedAt = WarsawTime.Now.ToString("dd.MM.yyyy, HH:mm", PlCulture);

        if (documentId.HasValue)
        {
            var timeline = await GetDocumentTimelineAsync(query.OrganizationId, documentId.Value, query.Category, ct);
            if (timeline is null)
                return null;

            var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(query.From, query.To);
            var searchTerm = query.Search?.Trim();
            var filteredEvents = timeline.Events.Where(ev =>
            {
                if (query.HideSystem && ev.Actor.IsSystem) return false;
                if (fromUtc.HasValue && ev.OccurredAt.UtcDateTime < fromUtc.Value) return false;
                if (toExclusiveUtc.HasValue && ev.OccurredAt.UtcDateTime >= toExclusiveUtc.Value) return false;
                if (!string.IsNullOrEmpty(searchTerm))
                {
                    var match = ev.Actor.DisplayName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                        || ev.Summary.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                        || (timeline.Document.Number?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false);
                    if (!match) return false;
                }
                return true;
            });

            var rows = new List<CsvExportRow>();
            var docTruncated = timeline.Truncated;
            foreach (var ev in filteredEvents)
            {
                var dtStr = ev.OccurredAt.ToString("dd.MM.yyyy, HH:mm", PlCulture);
                if (ev.Changes.Count == 0)
                {
                    if (rows.Count >= ExportMaxRows) { docTruncated = true; break; }
                    rows.Add(new CsvExportRow(
                        dtStr, ev.Actor.DisplayName,
                        timeline.Document.Number ?? "—", timeline.Document.Title ?? "—",
                        ev.ActionLabel, ev.Summary, ev.ObjectDisplayName ?? ev.ObjectLabel,
                        "—", "—", "—"));
                }
                else
                {
                    foreach (var ch in ev.Changes)
                    {
                        if (rows.Count >= ExportMaxRows) { docTruncated = true; break; }
                        rows.Add(new CsvExportRow(
                            dtStr, ev.Actor.DisplayName,
                            timeline.Document.Number ?? "—", timeline.Document.Title ?? "—",
                            ev.ActionLabel, ev.Summary, ev.ObjectDisplayName ?? ev.ObjectLabel,
                            ch.FieldLabel, ch.Before, ch.After));
                    }
                }
                if (docTruncated) break;
            }

            var meta = new CsvExportMetadata(
                orgName, query.OrganizationId, generatedAt,
                $"Umowa={timeline.Document.Number ?? documentId.Value.ToString()}, Od={query.From?.ToString("yyyy-MM-dd") ?? "początek"}, Do={query.To?.ToString("yyyy-MM-dd") ?? "dziś"}, Kategoria={query.Category}, UkryjSystem={query.HideSystem}",
                docTruncated);
            return (meta, rows);
        }

        // Full filtered operations export
        var docs = await LoadOrganizationDocumentsAsync(query.OrganizationId, ct);
        var contractors = await LoadOrganizationContractorsAsync(query.OrganizationId, ct);
        var stage1 = await LoadStage1OperationsAsync(query, docs, contractors, ct);

        var truncated = stage1.FilteredByCategory.Count > ExportMaxOperations;
        var exportGroups = stage1.FilteredByCategory.Take(ExportMaxOperations).ToList();
        var operations = await HydrateOperationDtosAsync(query.OrganizationId, exportGroups, docs, contractors, ct);

        var csvRows = new List<CsvExportRow>();
        var hitRowLimit = false;
        foreach (var op in operations)
        {
            var dtStr = op.OccurredAt.ToString("dd.MM.yyyy, HH:mm", PlCulture);
            var docNum = op.Subject?.Number ?? "Bez przypisanej umowy";
            var docTitle = op.Subject?.Title ?? "—";

            var addedAny = false;
            foreach (var grp in op.ChangeGroups)
            {
                foreach (var ch in grp.Changes)
                {
                    if (csvRows.Count >= ExportMaxRows) { truncated = true; hitRowLimit = true; break; }
                    addedAny = true;
                    csvRows.Add(new CsvExportRow(
                        dtStr, op.Actor.DisplayName, docNum, docTitle,
                        op.ActionLabel, op.Summary, grp.ObjectDisplayName ?? grp.ObjectLabel,
                        ch.FieldLabel, ch.Before, ch.After));
                }
                if (hitRowLimit) break;
            }

            if (!hitRowLimit && !addedAny)
            {
                if (csvRows.Count >= ExportMaxRows) { truncated = true; hitRowLimit = true; break; }
                csvRows.Add(new CsvExportRow(
                    dtStr, op.Actor.DisplayName, docNum, docTitle,
                    op.ActionLabel, op.Summary, op.ChangeGroups.FirstOrDefault()?.ObjectLabel ?? "Dokument",
                    "—", "—", "—"));
            }
            if (hitRowLimit) break;
        }

        var filterDesc = $"Od={query.From?.ToString("yyyy-MM-dd") ?? "początek"}, Do={query.To?.ToString("yyyy-MM-dd") ?? "dziś"}, Kategoria={query.Category}, UkryjSystem={query.HideSystem}, Szukaj={(string.IsNullOrWhiteSpace(query.Search) ? "brak" : query.Search)}";
        var metadata = new CsvExportMetadata(orgName, query.OrganizationId, generatedAt, filterDesc, truncated);
        return (metadata, csvRows);
    }

    private sealed record LightweightAuditRow(
        int Id,
        Guid? CorrelationId,
        int Type,
        int EntityType,
        DateTime CreatedDate,
        string? UserEmail,
        Guid? EntityId,
        Guid? ParentId,
        string? AffectedColumns,
        string? OldValuesIfStatusChange,
        string? NewValuesIfStatusChange);

    private sealed record Stage1OperationGroup(
        Guid CorrelationId,
        Guid? RootDocumentId,
        DateTime MaxCreatedDate,
        int MaxId,
        string? LastActorEmail,
        List<int> AuditLogIds,
        IReadOnlyList<string> Categories,
        bool HasDeletion,
        bool HasFinancial);

    private sealed record Stage1Result(
        AuditKpiDto Kpi,
        CategoryCountsDto CategoryCounts,
        List<Stage1OperationGroup> FilteredByCategory);

    private async Task<Stage1Result> LoadStage1OperationsAsync(
        OperationsQueryParams query,
        Dictionary<Guid, DocumentHeaderEntity> docs,
        Dictionary<Guid, string> contractors,
        CancellationToken ct)
    {
        var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(query.From, query.To);

        var q = db.AuditLogs
            .Where(a => a.OrganizationId == query.OrganizationId
                && a.Type != (int)RawAuditType.Unknown
                && !ExcludedDictionaryEntityTypes.Contains(a.EntityType)
                && !(a.EntityType == (int)RawEntityType.Unknown && a.ParentId == null));

        if (fromUtc.HasValue)
            q = q.Where(a => a.CreatedDate >= fromUtc.Value);
        if (toExclusiveUtc.HasValue)
            q = q.Where(a => a.CreatedDate < toExclusiveUtc.Value);

        // Stage 1 lightweight projection: pull Old/New JSON ONLY for rows touching DeletedDate/DeletedAt/IsWithdrawn (~6%)
        var rawRows = await q
            .Select(a => new LightweightAuditRow(
                a.Id,
                a.CorrelationId,
                a.Type,
                a.EntityType,
                a.CreatedDate,
                a.UserEmail,
                a.EntityId,
                a.ParentId,
                a.AffectedColumns,
                a.AffectedColumns != null && (a.AffectedColumns.Contains("DeletedDate") || a.AffectedColumns.Contains("DeletedAt") || a.AffectedColumns.Contains("IsWithdrawn"))
                    ? a.OldValues : null,
                a.AffectedColumns != null && (a.AffectedColumns.Contains("DeletedDate") || a.AffectedColumns.Contains("DeletedAt") || a.AffectedColumns.Contains("IsWithdrawn"))
                    ? a.NewValues : null))
            .ToListAsync(ct);

        // Build annex -> parent contract map for 2-hop resolution
        var annexToContract = docs.Values
            .Where(d => d.DocumentType == 2 && d.ParentId.HasValue)
            .ToDictionary(d => d.Id, d => d.ParentId!.Value);

        // Optional fallback lookup for orphaned File / Invoice rows with ParentId == null
        var orphanFileIds = rawRows
            .Where(r => r.EntityType == (int)RawEntityType.FileEntity && r.ParentId == null && r.EntityId.HasValue)
            .Select(r => r.EntityId!.Value)
            .Distinct()
            .ToList();
        var fileParentMap = await LoadFileParentsAsync(query.OrganizationId, orphanFileIds, ct);

        var orphanInvoiceIds = rawRows
            .Where(r => r.EntityType == (int)RawEntityType.InvoiceEntity && r.ParentId == null && r.EntityId.HasValue)
            .Select(r => r.EntityId!.Value)
            .Distinct()
            .ToList();
        var invoiceParentMap = await LoadInvoiceParentsAsync(query.OrganizationId, orphanInvoiceIds, ct);

        // Resolve RootDocumentId per row and group by (CorrelationId, RootDocumentId)
        var groupDict = new Dictionary<(Guid CorrId, Guid? RootDocId), List<(LightweightAuditRow Row, bool IsViaAnnex)>>();

        foreach (var row in rawRows)
        {
            if (query.HideSystem && AuditDomainRules.IsSystemActor(row.UserEmail))
                continue;

            var (rootDocId, isViaAnnex) = ResolveRootDocument(row.EntityType, row.EntityId, row.ParentId, docs, annexToContract, fileParentMap, invoiceParentMap);
            var corrId = ResolveCorrelationId(row.CorrelationId, row.Id);
            var key = (corrId, rootDocId);

            if (!groupDict.TryGetValue(key, out var list))
            {
                list = [];
                groupDict[key] = list;
            }
            list.Add((row, isViaAnnex));
        }

        // Precompute search matching contract IDs (2-hop aware, includes deleted contracts & contractor names)
        var searchTerm = query.Search?.Trim();
        var hasSearch = !string.IsNullOrEmpty(searchTerm);
        HashSet<Guid>? matchingContractIds = null;

        if (hasSearch)
        {
            matchingContractIds = [];
            foreach (var doc in docs.Values)
            {
                var contractorName = doc.ContractorId.HasValue && contractors.TryGetValue(doc.ContractorId.Value, out var cn) ? cn : null;
                bool matches =
                    (doc.Number is not null && doc.Number.Contains(searchTerm!, StringComparison.OrdinalIgnoreCase))
                    || (doc.InternalNumber is not null && doc.InternalNumber.Contains(searchTerm!, StringComparison.OrdinalIgnoreCase))
                    || (doc.Subject is not null && doc.Subject.Contains(searchTerm!, StringComparison.OrdinalIgnoreCase))
                    || (contractorName is not null && contractorName.Contains(searchTerm!, StringComparison.OrdinalIgnoreCase));

                if (matches)
                {
                    var rootId = doc.DocumentType == 2 && doc.ParentId.HasValue ? doc.ParentId.Value : doc.Id;
                    matchingContractIds.Add(rootId);
                }
            }
        }

        var preCategoryGroups = new List<Stage1OperationGroup>(groupDict.Count);

        foreach (var ((corrId, rootDocId), entries) in groupDict)
        {
            if (hasSearch)
            {
                var matchesDoc = rootDocId.HasValue && matchingContractIds!.Contains(rootDocId.Value);
                var matchesActor = entries.Any(e => e.Row.UserEmail is not null && e.Row.UserEmail.Contains(searchTerm!, StringComparison.OrdinalIgnoreCase));
                if (!matchesDoc && !matchesActor)
                    continue;
            }

            var cats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hasDeletion = false;
            var hasFinancial = false;

            foreach (var (row, isViaAnnex) in entries)
            {
                var (action, _) = AuditDomainRules.ResolveAction(
                    row.Type, row.EntityType, row.AffectedColumns, row.OldValuesIfStatusChange, row.NewValuesIfStatusChange);

                foreach (var c in AuditDomainRules.ClassifyCategories(row.EntityType, action, row.AffectedColumns, isViaAnnex))
                {
                    cats.Add(c);
                    if (c == AuditCategories.Deleted) hasDeletion = true;
                    if (c == AuditCategories.Financial) hasFinancial = true;
                }
            }

            var latestRow = entries.OrderByDescending(e => e.Row.CreatedDate).ThenByDescending(e => e.Row.Id).First().Row;
            preCategoryGroups.Add(new Stage1OperationGroup(
                corrId,
                rootDocId,
                latestRow.CreatedDate,
                latestRow.Id,
                latestRow.UserEmail,
                entries.Select(e => e.Row.Id).ToList(),
                cats.ToList(),
                hasDeletion,
                hasFinancial));
        }

        // KPI & categoryCounts computed BEFORE category filter (per SPEC-01 v2)
        var affectedDocsCount = preCategoryGroups
            .Where(g => g.RootDocumentId.HasValue)
            .Select(g => g.RootDocumentId!.Value)
            .Distinct()
            .Count();

        var kpi = new AuditKpiDto(
            preCategoryGroups.Count,
            preCategoryGroups.Count(g => g.HasDeletion),
            preCategoryGroups.Count(g => g.HasFinancial),
            affectedDocsCount);

        var categoryCounts = ComputeCategoryCounts(preCategoryGroups.Select(g => g.Categories));

        var filtered = string.Equals(query.Category, AuditCategories.All, StringComparison.OrdinalIgnoreCase)
            ? preCategoryGroups
            : preCategoryGroups.Where(g => g.Categories.Contains(query.Category, StringComparer.OrdinalIgnoreCase)).ToList();

        // Deterministic sort: newest first
        filtered.Sort((a, b) =>
        {
            var cmp = b.MaxCreatedDate.CompareTo(a.MaxCreatedDate);
            return cmp != 0 ? cmp : b.MaxId.CompareTo(a.MaxId);
        });

        return new Stage1Result(kpi, categoryCounts, filtered);
    }

    private async Task<IReadOnlyList<AuditOperationDto>> HydrateOperationDtosAsync(
        Guid organizationId,
        List<Stage1OperationGroup> pageGroups,
        Dictionary<Guid, DocumentHeaderEntity> docs,
        Dictionary<Guid, string> contractors,
        CancellationToken ct)
    {
        if (pageGroups.Count == 0)
            return [];

        var allIds = pageGroups.SelectMany(g => g.AuditLogIds).Distinct().ToList();
        var fullRowsById = new Dictionary<int, AuditLogEntity>(allIds.Count);

        // Chunked IN queries (max 500 per batch, avoids SQL Server 2100 param limit!)
        foreach (var chunk in allIds.Chunk(SqlInChunkSize))
        {
            var chunkList = chunk.ToList();
            var rows = await db.AuditLogs
                .Where(a => a.OrganizationId == organizationId && chunkList.Contains(a.Id))
                .ToListAsync(ct);

            foreach (var r in rows)
                fullRowsById[r.Id] = r;
        }

        var docNumberMap = BuildDocumentNumberMap(docs);
        var annexToContract = docs.Values
            .Where(d => d.DocumentType == 2 && d.ParentId.HasValue)
            .ToDictionary(d => d.Id, d => d.ParentId!.Value);

        // Batch-lookup standalone Invoice numbers and File names for non-contract rows on this page
        var standaloneInvoiceIds = fullRowsById.Values
            .Where(r => r.EntityType == (int)RawEntityType.InvoiceEntity && r.EntityId.HasValue)
            .Select(r => r.EntityId!.Value)
            .Distinct()
            .ToList();
        var invoiceLabelMap = new Dictionary<Guid, string>();
        if (standaloneInvoiceIds.Count > 0)
        {
            foreach (var chunk in standaloneInvoiceIds.Chunk(SqlInChunkSize))
            {
                var ids = chunk.ToList();
                var invRows = await db.Invoices
                    .Where(i => i.OrganizationId == organizationId && ids.Contains(i.Id))
                    .Select(i => new { i.Id, i.Number })
                    .ToListAsync(ct);
                foreach (var inv in invRows)
                    invoiceLabelMap[inv.Id] = !string.IsNullOrWhiteSpace(inv.Number) ? inv.Number.Trim() : $"Faktura #{inv.Id.ToString("N")[..8]}";
            }
        }

        var standaloneFileIds = fullRowsById.Values
            .Where(r => r.EntityType == (int)RawEntityType.FileEntity && r.EntityId.HasValue)
            .Select(r => r.EntityId!.Value)
            .Distinct()
            .ToList();
        var fileLabelMap = new Dictionary<Guid, string>();
        if (standaloneFileIds.Count > 0)
        {
            foreach (var chunk in standaloneFileIds.Chunk(SqlInChunkSize))
            {
                var ids = chunk.ToList();
                var fileRows = await db.Files
                    .Where(f => f.OrganizationId == organizationId && ids.Contains(f.Id))
                    .Select(f => new { f.Id, f.Name, f.Extension })
                    .ToListAsync(ct);
                foreach (var f in fileRows)
                {
                    var ext = !string.IsNullOrWhiteSpace(f.Extension) && !f.Name.EndsWith(f.Extension, StringComparison.OrdinalIgnoreCase)
                        ? (f.Extension.StartsWith('.') ? f.Extension : "." + f.Extension)
                        : "";
                    fileLabelMap[f.Id] = !string.IsNullOrWhiteSpace(f.Name) ? $"{f.Name.Trim()}{ext}" : $"Załącznik #{f.Id.ToString("N")[..8]}";
                }
            }
        }

        var result = new List<AuditOperationDto>(pageGroups.Count);

        foreach (var group in pageGroups)
        {
            var rows = group.AuditLogIds
                .Where(id => fullRowsById.ContainsKey(id))
                .Select(id => fullRowsById[id])
                .OrderBy(r => r.Id)
                .ToList();

            if (rows.Count == 0)
                continue;

            var primaryRow = SelectPrimaryRow(rows);
            var occurredAt = WarsawTime.ToPolishTime(rows.Min(r => r.CreatedDate));
            var isSystem = AuditDomainRules.IsSystemActor(primaryRow.UserEmail);
            var actor = new AuditActorDto(AuditDomainRules.FormatActorDisplayName(primaryRow.UserEmail), isSystem);

            AuditSubjectDto? subject = null;
            if (group.RootDocumentId.HasValue && docs.TryGetValue(group.RootDocumentId.Value, out var doc))
            {
                var contractorName = doc.ContractorId.HasValue && contractors.TryGetValue(doc.ContractorId.Value, out var cn) ? cn : null;
                subject = new AuditSubjectDto(
                    doc.Id,
                    doc.DocumentType == 2 ? AuditObjectTypes.Annex : AuditObjectTypes.Contract,
                    ResolveDocumentDisplayNumber(doc),
                    ResolveDocumentDisplayTitle(doc, contractorName),
                    doc.DeletedDate.HasValue,
                    CanOpenTimeline: true);
            }
            else
            {
                subject = BuildStandaloneSubject(primaryRow, invoiceLabelMap, fileLabelMap, contractors);
            }

            var changeGroups = new List<AuditChangeGroupDto>();
            var allFieldChanges = new List<AuditFieldChangeDto>();
            AuditAction? dominantAction = null;
            AuditLogEntity? dominantActionRow = null;
            string? dominantObjDisplayName = null;

            foreach (var row in rows)
            {
                var isViaAnnex = row.EntityType is (int)RawEntityType.AnnexHeaderEntity or (int)RawEntityType.AnnexChangeEntity
                    || (row.ParentId.HasValue && annexToContract.ContainsKey(row.ParentId.Value));

                var (rowAction, rowActionLabel) = AuditDomainRules.ResolveAction(
                    row.Type, row.EntityType, row.AffectedColumns, row.OldValues, row.NewValues);

                var (objType, objLabel) = AuditDomainRules.ResolveObjectType(row.EntityType);
                string? objDisplayName = objLabel;
                if (row.EntityId.HasValue && docs.TryGetValue(row.EntityId.Value, out var rowDoc) && rowDoc.DocumentType == 2)
                {
                    objDisplayName = !string.IsNullOrWhiteSpace(rowDoc.Number) ? $"Aneks {rowDoc.Number}" : "Aneks";
                }

                var nextDominant = PickDominantAction(dominantAction, rowAction);
                if (dominantAction is null || nextDominant != dominantAction)
                {
                    dominantAction = nextDominant;
                    dominantActionRow = row;
                    dominantObjDisplayName = objDisplayName;
                }

                var extracted = AuditDomainRules.ExtractFieldChanges(
                    row.Type, row.EntityType, rowAction, row.AffectedColumns, row.OldValues, row.NewValues,
                    contractors, docNumberMap);

                var changeDtos = extracted
                    .Select(c => new AuditFieldChangeDto(c.Field, c.FieldLabel, c.Before, c.After))
                    .ToList();

                allFieldChanges.AddRange(changeDtos);

                if (changeDtos.Count > 0)
                {
                    changeGroups.Add(new AuditChangeGroupDto(
                        objType,
                        objLabel,
                        objDisplayName,
                        rowAction,
                        rowActionLabel,
                        isViaAnnex,
                        changeDtos));
                }
            }

            var finalAction = dominantAction ?? AuditAction.Modified;
            var finalActionLabel = AuditDomainRules.GetActionLabel(finalAction);
            var summaryRow = dominantActionRow ?? primaryRow;
            var (_, summaryObjLabel) = AuditDomainRules.ResolveObjectType(summaryRow.EntityType);
            var summary = BuildOperationSummary(finalAction, summaryObjLabel, dominantObjDisplayName, allFieldChanges);
            var preview = BuildPreview(allFieldChanges, finalActionLabel);

            result.Add(new AuditOperationDto(
                group.CorrelationId,
                "Contracts",
                "Umowy",
                ConsistencyStatus.Complete,
                null,
                occurredAt,
                actor,
                subject,
                finalAction,
                finalActionLabel,
                summary,
                preview,
                HasDetails: changeGroups.Count > 0,
                group.Categories,
                changeGroups));
        }

        return result;
    }

    private async Task<Dictionary<Guid, DocumentHeaderEntity>> LoadOrganizationDocumentsAsync(Guid orgId, CancellationToken ct)
    {
        var list = await db.DocumentHeaders
            .Where(d => d.OrganizationId == orgId)
            .ToListAsync(ct);
        return list.ToDictionary(d => d.Id, d => d);
    }

    private async Task<Dictionary<Guid, string>> LoadOrganizationContractorsAsync(Guid orgId, CancellationToken ct)
    {
        var list = await db.Contractors
            .Where(c => c.OrganizationId == orgId && c.Name != null && c.Name != "")
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);
        return list.ToDictionary(c => c.Id, c => c.Name!.Trim());
    }

    private async Task<Dictionary<Guid, Guid>> LoadFileParentsAsync(Guid orgId, List<Guid> fileIds, CancellationToken ct)
    {
        var map = new Dictionary<Guid, Guid>();
        if (fileIds.Count == 0) return map;

        foreach (var chunk in fileIds.Chunk(SqlInChunkSize))
        {
            var ids = chunk.ToList();
            var rows = await db.Files
                .Where(f => f.OrganizationId == orgId && f.ParentId != null && ids.Contains(f.Id))
                .Select(f => new { f.Id, ParentId = f.ParentId!.Value })
                .ToListAsync(ct);
            foreach (var r in rows) map[r.Id] = r.ParentId;
        }
        return map;
    }

    private async Task<Dictionary<Guid, Guid>> LoadInvoiceParentsAsync(Guid orgId, List<Guid> invoiceIds, CancellationToken ct)
    {
        var map = new Dictionary<Guid, Guid>();
        if (invoiceIds.Count == 0) return map;

        foreach (var chunk in invoiceIds.Chunk(SqlInChunkSize))
        {
            var ids = chunk.ToList();
            var rows = await db.Invoices
                .Where(i => i.OrganizationId == orgId && i.DocumentId != null && ids.Contains(i.Id))
                .Select(i => new { i.Id, DocumentId = i.DocumentId!.Value })
                .ToListAsync(ct);
            foreach (var r in rows) map[r.Id] = r.DocumentId;
        }
        return map;
    }

    private static (Guid? RootDocId, bool IsViaAnnex) ResolveRootDocument(
        int entityType,
        Guid? entityId,
        Guid? parentId,
        Dictionary<Guid, DocumentHeaderEntity> docs,
        Dictionary<Guid, Guid> annexToContract,
        Dictionary<Guid, Guid> fileParentMap,
        Dictionary<Guid, Guid> invoiceParentMap)
    {
        if (entityType == (int)RawEntityType.ContractHeaderEntity && entityId.HasValue)
            return (entityId.Value, false);

        if (entityType == (int)RawEntityType.AnnexHeaderEntity)
        {
            if (parentId.HasValue) return (parentId.Value, true);
            if (entityId.HasValue && annexToContract.TryGetValue(entityId.Value, out var cId)) return (cId, true);
            return (entityId, true);
        }

        var effectiveParent = parentId;
        if (!effectiveParent.HasValue && entityId.HasValue)
        {
            if (entityType == (int)RawEntityType.FileEntity && fileParentMap.TryGetValue(entityId.Value, out var fp))
                effectiveParent = fp;
            else if (entityType == (int)RawEntityType.InvoiceEntity && invoiceParentMap.TryGetValue(entityId.Value, out var ip))
                effectiveParent = ip;
        }

        if (effectiveParent.HasValue)
        {
            if (annexToContract.TryGetValue(effectiveParent.Value, out var grandParent))
                return (grandParent, true);

            if (docs.ContainsKey(effectiveParent.Value))
                return (effectiveParent.Value, entityType == (int)RawEntityType.AnnexChangeEntity);
        }

        return (null, false);
    }

    private static bool IsRowViaAnnex(AuditLogEntity row, Guid rootContractId, Dictionary<Guid, DocumentHeaderEntity> annexDocs)
    {
        if (row.EntityType is (int)RawEntityType.AnnexHeaderEntity or (int)RawEntityType.AnnexChangeEntity)
            return true;
        if (row.ParentId.HasValue && annexDocs.ContainsKey(row.ParentId.Value))
            return true;
        if (row.EntityId.HasValue && annexDocs.ContainsKey(row.EntityId.Value))
            return true;
        return false;
    }

    private static Guid ResolveCorrelationId(Guid? correlationId, int rowId)
    {
        if (correlationId.HasValue && correlationId.Value != Guid.Empty)
            return correlationId.Value;

        // Deterministic synthetic GUID from AuditLog.Id so null CorrelationId never merges unrelated rows or changes across requests
        Span<byte> bytes = stackalloc byte[16];
        bytes[0] = 0xAA;
        bytes[1] = 0x01;
        BitConverter.TryWriteBytes(bytes[12..], rowId);
        return new Guid(bytes);
    }

    private static AuditLogEntity SelectPrimaryRow(List<AuditLogEntity> rows) =>
        rows.OrderBy(r => r.EntityType switch
            {
                (int)RawEntityType.ContractHeaderEntity => 0,
                (int)RawEntityType.AnnexHeaderEntity => 1,
                (int)RawEntityType.AnnexChangeEntity => 2,
                (int)RawEntityType.CruPublications => 3,
                (int)RawEntityType.DocumentApprovalEvent => 4,
                _ => 10
            })
            .ThenBy(r => r.Id)
            .First();

    private static AuditAction PickDominantAction(AuditAction? current, AuditAction candidate)
    {
        if (current is null) return candidate;
        return Priority(candidate) < Priority(current.Value) ? candidate : current.Value;

        static int Priority(AuditAction a) => a switch
        {
            AuditAction.Deleted => 0,
            AuditAction.CruWithdrawn => 1,
            AuditAction.Restored => 2,
            AuditAction.CruPublished => 3,
            AuditAction.Approved => 4,
            AuditAction.Added => 5,
            _ => 6
        };
    }

    private static CategoryCountsDto ComputeCategoryCounts(IEnumerable<IReadOnlyList<string>> categorySets)
    {
        int all = 0, fin = 0, del = 0, annex = 0, dates = 0, cru = 0;
        foreach (var set in categorySets)
        {
            all++;
            if (set.Contains(AuditCategories.Financial, StringComparer.OrdinalIgnoreCase)) fin++;
            if (set.Contains(AuditCategories.Deleted, StringComparer.OrdinalIgnoreCase)) del++;
            if (set.Contains(AuditCategories.Annex, StringComparer.OrdinalIgnoreCase)) annex++;
            if (set.Contains(AuditCategories.Dates, StringComparer.OrdinalIgnoreCase)) dates++;
            if (set.Contains(AuditCategories.Cru, StringComparer.OrdinalIgnoreCase)) cru++;
        }
        return new CategoryCountsDto(all, fin, del, annex, dates, cru);
    }

    private static Dictionary<Guid, string> BuildDocumentNumberMap(Dictionary<Guid, DocumentHeaderEntity> docs) =>
        docs.Values.ToDictionary(
            d => d.Id,
            d => !string.IsNullOrWhiteSpace(d.Number)
                ? d.Number!.Trim()
                : !string.IsNullOrWhiteSpace(d.InternalNumber)
                    ? d.InternalNumber!.Trim()
                    : $"Umowa #{d.Id.ToString("N")[..8]}");

    private static AuditSubjectDto? BuildStandaloneSubject(
        AuditLogEntity primaryRow,
        Dictionary<Guid, string> invoiceLabelMap,
        Dictionary<Guid, string> fileLabelMap,
        Dictionary<Guid, string> contractors)
    {
        var id = primaryRow.EntityId ?? Guid.Empty;
        return (RawEntityType)primaryRow.EntityType switch
        {
            RawEntityType.InvoiceEntity => new AuditSubjectDto(
                id, AuditObjectTypes.Invoice,
                primaryRow.EntityId.HasValue && invoiceLabelMap.TryGetValue(primaryRow.EntityId.Value, out var invNum)
                    ? invNum
                    : (id != Guid.Empty ? $"Faktura #{id.ToString("N")[..8]}" : "Faktura"),
                "Faktura niepowiązana z umową",
                IsDeleted: false,
                CanOpenTimeline: false),
            RawEntityType.FileEntity => new AuditSubjectDto(
                id, AuditObjectTypes.File,
                primaryRow.EntityId.HasValue && fileLabelMap.TryGetValue(primaryRow.EntityId.Value, out var fName)
                    ? fName
                    : (id != Guid.Empty ? $"Załącznik #{id.ToString("N")[..8]}" : "Załącznik"),
                "Załącznik niepowiązany z umową",
                IsDeleted: false,
                CanOpenTimeline: false),
            RawEntityType.Contractor => new AuditSubjectDto(
                id, "Contractor",
                primaryRow.EntityId.HasValue && contractors.TryGetValue(primaryRow.EntityId.Value, out var cName)
                    ? cName
                    : "Kontrahent",
                "Kartoteka kontrahentów (poza umową)",
                IsDeleted: false,
                CanOpenTimeline: false),
            RawEntityType.Representative => new AuditSubjectDto(
                id, "Representative",
                "Reprezentant kontrahenta",
                "Kartoteka kontrahentów (poza umową)",
                IsDeleted: false,
                CanOpenTimeline: false),
            _ => null
        };
    }

    private static string ResolveDocumentDisplayNumber(DocumentHeaderEntity? doc)
    {
        if (doc is null) return "Dokument usunięty";
        if (!string.IsNullOrWhiteSpace(doc.Number)) return doc.Number.Trim();
        if (!string.IsNullOrWhiteSpace(doc.InternalNumber)) return doc.InternalNumber.Trim();
        return $"Umowa #{doc.Id.ToString("N")[..8]} (bez numeru)";
    }

    private static string? ResolveDocumentDisplayTitle(DocumentHeaderEntity? doc, string? contractorName)
    {
        if (doc is null) return null;
        var subj = doc.Subject?.Trim();
        if (!string.IsNullOrWhiteSpace(subj) && subj != "-") return subj;
        if (!string.IsNullOrWhiteSpace(contractorName)) return $"Kontrahent: {contractorName}";
        return null;
    }

    private static DocumentSummaryDto BuildDocumentSummary(
        Guid id,
        DocumentHeaderEntity? doc,
        Dictionary<Guid, string> contractors,
        int totalOperations,
        int annexCount)
    {
        if (doc is null)
        {
            return new DocumentSummaryDto(
                id, AuditObjectTypes.Contract, $"Umowa #{id.ToString("N")[..8]}", "Dokument usunięty z bazy",
                null, null, null, "PLN", DocumentStatusCode.Deleted, "Usunięta", true, totalOperations, annexCount);
        }

        var isDeleted = doc.DeletedDate.HasValue;
        var statusCode = isDeleted ? DocumentStatusCode.Deleted : DocumentStatusCode.Active;
        var statusLabel = isDeleted ? "Usunięta" : "Aktywna";
        var contractorName = doc.ContractorId.HasValue && contractors.TryGetValue(doc.ContractorId.Value, out var cn) ? cn : null;

        return new DocumentSummaryDto(
            doc.Id,
            AuditObjectTypes.Contract,
            ResolveDocumentDisplayNumber(doc),
            ResolveDocumentDisplayTitle(doc, contractorName),
            contractorName,
            doc.ContractGrossValue,
            doc.ContractGrossValue.HasValue ? AuditDomainRules.FormatMoney(doc.ContractGrossValue.Value) : null,
            "PLN",
            statusCode,
            statusLabel,
            isDeleted,
            totalOperations,
            annexCount);
    }

    private static string BuildOperationSummary(
        AuditAction action,
        string objectLabel,
        string? objectDisplayName,
        List<AuditFieldChangeDto> changes)
    {
        var rawTarget = objectDisplayName ?? objectLabel;
        var accTarget = ToAccusativePolish(rawTarget);

        if (action == AuditAction.Deleted) return $"Usunięto {accTarget}";
        if (action == AuditAction.Restored) return $"Przywrócono {accTarget}";
        if (action == AuditAction.CruPublished) return "Opublikowano lub zaktualizowano wpis w CRU";
        if (action == AuditAction.CruWithdrawn) return "Wycofano publikację z CRU";
        if (action == AuditAction.Approved) return "Zarejestrowano akceptację w obiegu dokumentu";

        if (changes.Count == 1)
            return $"{AuditDomainRules.GetActionLabel(action)}: {changes[0].FieldLabel.ToLowerInvariant()} ({rawTarget.ToLowerInvariant()})";

        if (changes.Count > 1)
            return $"{AuditDomainRules.GetActionLabel(action)} {accTarget} ({changes.Count} {PluralizeFieldsPl(changes.Count)})";

        return $"{AuditDomainRules.GetActionLabel(action)} {accTarget}";
    }

    private static string ToAccusativePolish(string label) => label switch
    {
        "Umowa" => "umowę",
        "Faktura" => "fakturę",
        "Zmiana z aneksu" => "zmianę z aneksu",
        "Zmiana warunków umowy" => "zmianę warunków umowy",
        "Publikacja CRU" => "publikację CRU",
        "Klasyfikacja budżetowa" => "klasyfikację budżetową",
        "Akceptacja" => "akceptację",
        _ => label.ToLowerInvariant()
    };

    private static string PluralizeFieldsPl(int count)
    {
        if (count == 1) return "pole";
        var mod10 = count % 10;
        var mod100 = count % 100;
        if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return "pola";
        return "pól";
    }

    private static string BuildPreview(List<AuditFieldChangeDto> changes, string fallback)
    {
        if (changes.Count == 0) return fallback;
        var first = changes[0];
        if (first.Before != "—" && first.After != "—")
            return $"{first.FieldLabel}: {first.Before} → {first.After}";
        if (first.After != "—")
            return $"{first.FieldLabel}: {first.After}";
        return $"{first.FieldLabel}: {first.Before}";
    }
}
