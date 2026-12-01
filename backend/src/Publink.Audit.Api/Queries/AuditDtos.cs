using Publink.Audit.Api.Domain;

namespace Publink.Audit.Api.Queries;

public sealed record OrganizationDto(
    Guid Id,
    string DisplayName,
    bool HasOfficialName,
    int AuditEventCount,
    DateTimeOffset? EarliestEventAt,
    DateTimeOffset? LatestEventAt);

public sealed record AuditKpiDto(
    int Operations,
    int Deletions,
    int FinancialChanges,
    int AffectedDocuments);

public sealed record CategoryCountsDto(
    int All,
    int Financial,
    int Deleted,
    int Annex,
    int Dates,
    int Cru);

public sealed record AuditActorDto(
    string DisplayName,
    bool IsSystem);

public sealed record AuditSubjectDto(
    Guid Id,
    string Type,
    string? Number,
    string? Title,
    bool IsDeleted,
    bool CanOpenTimeline);

public sealed record AuditFieldChangeDto(
    string Field,
    string FieldLabel,
    string Before,
    string After);

public sealed record AuditChangeGroupDto(
    string ObjectType,
    string ObjectLabel,
    string? ObjectDisplayName,
    AuditAction Action,
    string ActionLabel,
    bool IsViaAnnex,
    IReadOnlyList<AuditFieldChangeDto> Changes);

public sealed record AuditOperationDto(
    Guid CorrelationId,
    string SourceModule,
    string SourceModuleLabel,
    ConsistencyStatus ConsistencyStatus,
    string? ConsistencyIssue,
    DateTimeOffset OccurredAt,
    AuditActorDto Actor,
    AuditSubjectDto? Subject,
    AuditAction Action,
    string ActionLabel,
    string Summary,
    string Preview,
    bool HasDetails,
    IReadOnlyList<string> Categories,
    IReadOnlyList<AuditChangeGroupDto> ChangeGroups);

public sealed record AuditOperationsResponse(
    Guid OrganizationId,
    string Timezone,
    int Page,
    int PageSize,
    int TotalCount,
    AuditKpiDto Kpi,
    CategoryCountsDto CategoryCounts,
    IReadOnlyList<AuditOperationDto> Items);

public sealed record AuditedDocumentRowDto(
    Guid Id,
    string Type,
    string? Number,
    string? Title,
    string? ContractorName,
    string? GrossValueFormatted,
    DocumentStatusCode StatusCode,
    string StatusLabel,
    bool IsDeleted,
    int OperationsCount,
    int DeletionsCount,
    int FinancialChangesCount,
    int AnnexCount,
    DateTimeOffset LastChangedAt,
    string LastActorName);

public sealed record AuditedDocumentsResponse(
    Guid OrganizationId,
    string Timezone,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<AuditedDocumentRowDto> Items);

public sealed record DocumentSummaryDto(
    Guid Id,
    string Type,
    string? Number,
    string? Title,
    string? ContractorName,
    decimal? GrossValue,
    string? GrossValueFormatted,
    string Currency,
    DocumentStatusCode StatusCode,
    string StatusLabel,
    bool IsDeleted,
    int TotalOperations,
    int AnnexCount);

public sealed record TimelineEventDto(
    Guid CorrelationId,
    string SourceModule,
    string SourceModuleLabel,
    ConsistencyStatus ConsistencyStatus,
    string? ConsistencyIssue,
    DateTimeOffset OccurredAt,
    AuditActorDto Actor,
    int IndentLevel,
    bool IsViaAnnex,
    string ObjectType,
    string ObjectLabel,
    string? ObjectDisplayName,
    AuditAction Action,
    string ActionLabel,
    string Summary,
    IReadOnlyList<string> Categories,
    IReadOnlyList<AuditFieldChangeDto> Changes);

public sealed record DocumentTimelineResponse(
    Guid OrganizationId,
    string Timezone,
    DateTimeOffset GeneratedAt,
    ConsistencyStatus ConsistencyStatus,
    bool Truncated,
    CategoryCountsDto CategoryCounts,
    DocumentSummaryDto Document,
    IReadOnlyList<TimelineEventDto> Events);

public sealed record OperationsQueryParams(
    Guid OrganizationId,
    DateOnly? From,
    DateOnly? To,
    string Category,
    string? Search,
    bool HideSystem,
    int Page,
    int PageSize);
