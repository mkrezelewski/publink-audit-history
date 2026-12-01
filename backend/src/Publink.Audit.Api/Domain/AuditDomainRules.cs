using System.Globalization;
using System.Text.Json;

namespace Publink.Audit.Api.Domain;

public sealed record AuditFieldChange(
    string Field,
    string FieldLabel,
    string Before,
    string After);

public static class AuditDomainRules
{
    private const int MaxJsonLength = 65_536;
    private static readonly JsonDocumentOptions SafeJsonOptions = new() { MaxDepth = 16 };
    private static readonly CultureInfo PlCulture = new("pl-PL");

    private static readonly HashSet<int> DictionaryNoiseEntityTypes =
    [
        (int)RawEntityType.Tag,
        (int)RawEntityType.TagAssignment,
        (int)RawEntityType.TagRelation,
        (int)RawEntityType.ApprovalFlow,
        (int)RawEntityType.DocumentTemplate
    ];

    private static readonly HashSet<string> FinancialFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "ContractGrossValue", "ContractNetValue", "ContractValue",
        "GrossValue", "NetValue", "PaymentValue", "Value", "Amount", "FundsSecured"
    };

    private static readonly HashSet<string> DateFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConclusionDate", "EffectiveDate", "ExecutionDate", "TerminationDate",
        "PaymentDueDate", "PaymentDate", "ChangeDate", "IssueDate"
    };

    private static readonly HashSet<string> MoneyFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "ContractGrossValue", "ContractNetValue", "ContractValue",
        "GrossValue", "NetValue", "PaymentValue", "Value", "Amount"
    };

    private static readonly HashSet<string> CruPayloadFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "SentPayload", "CruDetailsPayload"
    };

    private static readonly HashSet<string> ExternalIdFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "OrdererId", "SubUnitId", "UnitId", "EngagementId", "TaskId", "UnitConstId", "ContractorConstId"
    };

    private static readonly HashSet<string> DisclosureAllowedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Scope", "Basis", "ExcludingAuthority"
    };

    private static readonly Dictionary<string, string> FieldLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Number"] = "Numer dokumentu",
        ["ContractNumber"] = "Numer umowy",
        ["InternalNumber"] = "Numer wewnętrzny",
        ["Subject"] = "Przedmiot umowy",
        ["SubjectValueDescription"] = "Opis wartości przedmiotu",
        ["Description"] = "Opis",
        ["ContractGrossValue"] = "Wartość brutto",
        ["ContractNetValue"] = "Wartość netto",
        ["ContractValue"] = "Wartość umowy",
        ["GrossValue"] = "Wartość brutto",
        ["NetValue"] = "Wartość netto",
        ["PaymentValue"] = "Kwota raty",
        ["Value"] = "Kwota",
        ["Amount"] = "Kwota",
        ["FundsSecured"] = "Środki zabezpieczone w planie",
        ["ConclusionDate"] = "Data zawarcia",
        ["EffectiveDate"] = "Data rozpoczęcia obowiązywania",
        ["ExecutionDate"] = "Data zakończenia realizacji",
        ["TerminationDate"] = "Data rozwiązania",
        ["PaymentDueDate"] = "Termin płatności",
        ["PaymentDate"] = "Data płatności",
        ["IssueDate"] = "Data wystawienia",
        ["ChangeDate"] = "Data zmiany",
        ["IndefinitePeriod"] = "Czas nieokreślony",
        ["Reason"] = "Powód zmiany / aneksu",
        ["ContractorId"] = "Kontrahent",
        ["ContractorName"] = "Kontrahent",
        ["OrdererId"] = "Zamawiający",
        ["SubUnitId"] = "Komórka organizacyjna",
        ["ProcurementBasisId"] = "Podstawa PZP",
        ["ProcurementBasisText"] = "Opis podstawy PZP",
        ["ApprovalStatus"] = "Status akceptacji",
        ["ContractType"] = "Typ umowy",
        ["OutgoingContractType"] = "Rodzaj umowy wydatkowej",
        ["ContractFlags"] = "Oznaczenia umowy",
        ["InvoiceFlags"] = "Oznaczenia faktury",
        ["Status"] = "Status",
        ["InvoiceStatus"] = "Status faktury",
        ["Confidentiality"] = "Poufność",
        ["Name"] = "Nazwa",
        ["Extension"] = "Rozszerzenie pliku",
        ["DocumentId"] = "Powiązana umowa",
        ["IsForeignFunding"] = "Finansowanie zewnętrzne / UE",
        ["Type"] = "Rodzaj",
        ["PublishedAt"] = "Data publikacji w CRU",
        ["CruSystemNumber"] = "Numer w CRU",
        ["CruContractStatus"] = "Status w CRU",
        ["IsWithdrawn"] = "Wycofano z CRU",
        ["HasPublishedUpdate"] = "Zaktualizowano w CRU",
        ["SentPayload"] = "Dane wysłane do CRU",
        ["SentPayloadAt"] = "Data wysłania do CRU",
        ["CruDetailsPayload"] = "Szczegóły z CRU",
        ["Scope"] = "Zakres wyłączenia jawności",
        ["Basis"] = "Podstawa prawna wyłączenia",
        ["ExcludingAuthority"] = "Organ wyłączający jawność",
        ["Action"] = "Decyzja w obiegu",
        ["StepOrder"] = "Etap akceptacji",
        ["Round"] = "Runda akceptacji",
        ["Section"] = "Dział",
        ["Chapter"] = "Rozdział",
        ["Paragraph"] = "Paragraf",
        ["Year"] = "Rok budżetowy",
        ["DeletedDate"] = "Status dokumentu",
        ["DeletedAt"] = "Status dokumentu",
        ["Comment"] = "Uwagi"
    };

    public static bool IsNoise(int rawType, int rawEntityType, Guid? parentId)
    {
        if (rawType == (int)RawAuditType.Unknown)
            return true;

        if (DictionaryNoiseEntityTypes.Contains(rawEntityType))
            return true;

        if (rawEntityType == (int)RawEntityType.Unknown && parentId is null)
            return true;

        return false;
    }

    public static bool IsSystemActor(string? userEmail)
    {
        if (string.IsNullOrWhiteSpace(userEmail))
            return true;

        var trimmed = userEmail.Trim();
        return trimmed.StartsWith("System —", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("System -", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "System", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatActorDisplayName(string? userEmail)
    {
        if (IsSystemActor(userEmail))
            return "System (automatycznie)";

        return userEmail!.Trim();
    }

    public static (string ObjectType, string ObjectLabel) ResolveObjectType(int rawEntityType) =>
        (RawEntityType)rawEntityType switch
        {
            RawEntityType.ContractHeaderEntity => (AuditObjectTypes.Contract, "Umowa"),
            RawEntityType.AnnexHeaderEntity => (AuditObjectTypes.Annex, "Aneks"),
            RawEntityType.AnnexChangeEntity => (AuditObjectTypes.AnnexChange, "Zmiana z aneksu"),
            RawEntityType.FileEntity => (AuditObjectTypes.File, "Załącznik"),
            RawEntityType.InvoiceEntity => (AuditObjectTypes.Invoice, "Faktura"),
            RawEntityType.PaymentScheduleEntity => (AuditObjectTypes.PaymentSchedule, "Harmonogram płatności"),
            RawEntityType.ContractFundingEntity => (AuditObjectTypes.ContractFunding, "Finansowanie umowy"),
            RawEntityType.Obligations => (AuditObjectTypes.Obligation, "Zaangażowanie budżetowe"),
            RawEntityType.CruPublications => (AuditObjectTypes.CruPublication, "Publikacja CRU"),
            RawEntityType.ContractChange => (AuditObjectTypes.ContractChange, "Zmiana warunków umowy"),
            RawEntityType.Disclosure => (AuditObjectTypes.Disclosure, "Wyłączenie jawności"),
            RawEntityType.DocumentBudgetPosition => (AuditObjectTypes.BudgetPosition, "Klasyfikacja budżetowa"),
            RawEntityType.DocumentApprovalEvent => (AuditObjectTypes.ApprovalEvent, "Akceptacja"),
            _ => (AuditObjectTypes.Other, "Inny dokument")
        };

    public static string GetActionLabel(AuditAction action) => action switch
    {
        AuditAction.Added => "Dodano",
        AuditAction.Modified => "Zmieniono",
        AuditAction.Deleted => "Usunięto",
        AuditAction.Restored => "Przywrócono",
        AuditAction.CruPublished => "Opublikowano w CRU",
        AuditAction.CruWithdrawn => "Wycofano z CRU",
        AuditAction.Approved => "Zaakceptowano",
        _ => "Zmieniono"
    };

    public static (AuditAction Action, string ActionLabel) ResolveAction(
        int rawType,
        int rawEntityType,
        string? affectedColumnsJson,
        string? oldValuesJson,
        string? newValuesJson)
    {
        if (rawType == (int)RawAuditType.Deleted)
            return (AuditAction.Deleted, GetActionLabel(AuditAction.Deleted));

        var affected = ParseAffectedColumns(affectedColumnsJson);
        var oldDict = ParseJsonObject(oldValuesJson);
        var newDict = ParseJsonObject(newValuesJson);

        // Soft-delete / Restore check BEFORE approval/entity-specific rules
        var deleteCol = affected.FirstOrDefault(c =>
            c.Equals("DeletedDate", StringComparison.OrdinalIgnoreCase)
            || c.Equals("DeletedAt", StringComparison.OrdinalIgnoreCase));

        if (deleteCol is not null)
        {
            var oldHasVal = HasNonNullValue(oldDict, deleteCol);
            var newHasVal = HasNonNullValue(newDict, deleteCol);

            if (!oldHasVal && newHasVal)
                return (AuditAction.Deleted, GetActionLabel(AuditAction.Deleted));

            if (oldHasVal && !newHasVal)
                return (AuditAction.Restored, GetActionLabel(AuditAction.Restored));
        }

        if (rawEntityType == (int)RawEntityType.DocumentApprovalEvent)
            return (AuditAction.Approved, GetActionLabel(AuditAction.Approved));

        if (rawEntityType == (int)RawEntityType.CruPublications)
        {
            if (rawType == (int)RawAuditType.Added)
                return (AuditAction.CruPublished, GetActionLabel(AuditAction.CruPublished));

            if (affected.Contains("IsWithdrawn", StringComparer.OrdinalIgnoreCase))
            {
                var oldWithdrawn = TryGetBool(oldDict, "IsWithdrawn");
                var newWithdrawn = TryGetBool(newDict, "IsWithdrawn");
                if (oldWithdrawn != true && newWithdrawn == true)
                    return (AuditAction.CruWithdrawn, GetActionLabel(AuditAction.CruWithdrawn));
            }

            if (affected.Contains("PublishedAt", StringComparer.OrdinalIgnoreCase)
                || affected.Contains("CruSystemNumber", StringComparer.OrdinalIgnoreCase))
            {
                return (AuditAction.CruPublished, GetActionLabel(AuditAction.CruPublished));
            }

            return (AuditAction.Modified, GetActionLabel(AuditAction.Modified));
        }

        if (rawType == (int)RawAuditType.Added)
            return (AuditAction.Added, GetActionLabel(AuditAction.Added));

        return (AuditAction.Modified, GetActionLabel(AuditAction.Modified));
    }

    public static IReadOnlyList<string> ClassifyCategories(
        int rawEntityType,
        AuditAction action,
        string? affectedColumnsJson,
        bool isViaAnnex)
    {
        var cats = new List<string>(5);
        var affected = ParseAffectedColumns(affectedColumnsJson);

        bool isFinancialEntity = rawEntityType is (int)RawEntityType.PaymentScheduleEntity
            or (int)RawEntityType.ContractFundingEntity
            or (int)RawEntityType.Obligations
            or (int)RawEntityType.DocumentBudgetPosition;

        if (isFinancialEntity || affected.Any(c => FinancialFields.Contains(c)))
            cats.Add(AuditCategories.Financial);

        if (action == AuditAction.Deleted)
            cats.Add(AuditCategories.Deleted);

        if (isViaAnnex || rawEntityType is (int)RawEntityType.AnnexHeaderEntity or (int)RawEntityType.AnnexChangeEntity)
            cats.Add(AuditCategories.Annex);

        if (affected.Any(c => DateFields.Contains(c)))
            cats.Add(AuditCategories.Dates);

        if (rawEntityType is (int)RawEntityType.CruPublications or (int)RawEntityType.Disclosure)
            cats.Add(AuditCategories.Cru);

        return cats;
    }

    public static IReadOnlyList<AuditFieldChange> ExtractFieldChanges(
        int rawType,
        int rawEntityType,
        AuditAction resolvedAction,
        string? affectedColumnsJson,
        string? oldValuesJson,
        string? newValuesJson,
        IReadOnlyDictionary<Guid, string>? contractorNames = null,
        IReadOnlyDictionary<Guid, string>? documentNumbers = null)
    {
        var oldDict = ParseJsonObject(oldValuesJson);
        var newDict = ParseJsonObject(newValuesJson);
        var affected = ParseAffectedColumns(affectedColumnsJson);

        IEnumerable<string> fieldsToInspect;
        if (affected.Count > 0)
        {
            fieldsToInspect = affected;
        }
        else if (rawType == (int)RawAuditType.Added)
        {
            fieldsToInspect = newDict.Keys;
        }
        else if (rawType == (int)RawAuditType.Deleted)
        {
            fieldsToInspect = oldDict.Keys;
        }
        else
        {
            fieldsToInspect = oldDict.Keys.Union(newDict.Keys, StringComparer.OrdinalIgnoreCase);
        }

        var result = new List<AuditFieldChange>();
        var cruPayloadAdded = false;

        foreach (var rawField in fieldsToInspect)
        {
            // Disclosure (17) PII / confidentiality redaction
            if (rawEntityType == (int)RawEntityType.Disclosure && !DisclosureAllowedFields.Contains(rawField))
                continue;

            // Only allowlisted domain fields
            if (!FieldLabels.TryGetValue(rawField, out var label))
                continue;

            // Replace raw CRU JSON payloads with clean summary
            if (CruPayloadFields.Contains(rawField))
            {
                if (!cruPayloadAdded)
                {
                    cruPayloadAdded = true;
                    result.Add(new AuditFieldChange(rawField, label, "—", "Zaktualizowano dane wysłane do CRU"));
                }
                continue;
            }

            // Friendly representation for soft-delete / restore
            if (rawField.Equals("DeletedDate", StringComparison.OrdinalIgnoreCase)
                || rawField.Equals("DeletedAt", StringComparison.OrdinalIgnoreCase))
            {
                if (resolvedAction == AuditAction.Deleted)
                {
                    var deletedAt = FormatValue(rawField, GetValue(newDict, rawField), contractorNames, documentNumbers);
                    result.Add(new AuditFieldChange(rawField, label, "Aktywny", $"Usunięty ({deletedAt})"));
                    continue;
                }
                if (resolvedAction == AuditAction.Restored)
                {
                    result.Add(new AuditFieldChange(rawField, label, "Usunięty", "Przywrócony (Aktywny)"));
                    continue;
                }
            }

            var before = FormatValue(rawField, GetValue(oldDict, rawField), contractorNames, documentNumbers);
            var after = FormatValue(rawField, GetValue(newDict, rawField), contractorNames, documentNumbers);

            // Skip empty-to-empty noise on Added/Deleted
            if (before == "—" && after == "—")
                continue;

            result.Add(new AuditFieldChange(rawField, label, before, after));
        }

        return result;
    }

    public static string FormatMoney(decimal value)
    {
        var formatted = value.ToString("N2", PlCulture).Replace(' ', '\u00A0');
        return $"{formatted}\u00A0zł";
    }

    public static string FormatValue(
        string field,
        string? rawValue,
        IReadOnlyDictionary<Guid, string>? contractorNames = null,
        IReadOnlyDictionary<Guid, string>? documentNumbers = null)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return "—";

        var trimmed = rawValue.Trim();

        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase))
            return "Tak";
        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase))
            return "Nie";

        if (MoneyFields.Contains(field)
            && decimal.TryParse(trimmed, NumberStyles.Any, CultureInfo.InvariantCulture, out var money))
        {
            return FormatMoney(money);
        }

        if (field.Equals("ContractorId", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(trimmed, out var contractorGuid))
        {
            if (contractorNames is not null && contractorNames.TryGetValue(contractorGuid, out var name) && !string.IsNullOrWhiteSpace(name))
                return name;
            return FormatExternalRef(contractorGuid);
        }

        if (field.Equals("DocumentId", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(trimmed, out var docGuid))
        {
            if (documentNumbers is not null && documentNumbers.TryGetValue(docGuid, out var num) && !string.IsNullOrWhiteSpace(num))
                return num;
            return FormatExternalRef(docGuid);
        }

        if (ExternalIdFields.Contains(field) && Guid.TryParse(trimmed, out var extGuid))
            return FormatExternalRef(extGuid);

        if (Guid.TryParse(trimmed, out var anyGuid))
            return $"Referencja ({anyGuid.ToString("N")[..8]})";

        if (DateFields.Contains(field) || field.EndsWith("Date", StringComparison.OrdinalIgnoreCase) || field.EndsWith("At", StringComparison.OrdinalIgnoreCase))
        {
            if (DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, out var dOnly))
                return dOnly.ToString("dd.MM.yyyy", PlCulture);

            // Handle date-only fields serialized as "YYYY-MM-DDT00:00:00" without timezone offset (avoid +1h/+2h shift!)
            if (DateFields.Contains(field)
                && !trimmed.EndsWith('Z')
                && !trimmed.Contains('+')
                && DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDateOnly)
                && localDateOnly.TimeOfDay == TimeSpan.Zero)
            {
                return localDateOnly.ToString("dd.MM.yyyy", PlCulture);
            }

            if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            {
                var pl = WarsawTime.ToPolishTime(dto.UtcDateTime);
                return pl.Hour == 0 && pl.Minute == 0 && pl.Second == 0
                    ? pl.ToString("dd.MM.yyyy", PlCulture)
                    : pl.ToString("dd.MM.yyyy, HH:mm", PlCulture);
            }
        }

        return trimmed.Length > 200 ? trimmed[..200] + "…" : trimmed;
    }

    public static string FormatExternalRef(Guid id) =>
        $"Podmiot zewnętrzny (ref. {id.ToString("N")[..8]})";

    public static List<string> ParseAffectedColumns(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength)
            return [];

        try
        {
            using var doc = JsonDocument.Parse(json, SafeJsonOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s);
                }
            }
            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static Dictionary<string, string?> ParseJsonObject(string? json)
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength)
            return dict;

        try
        {
            using var doc = JsonDocument.Parse(json, SafeJsonOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return dict;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    _ => prop.Value.GetRawText()
                };
            }
        }
        catch (JsonException)
        {
            // Graceful degradation on malformed JSON
        }

        return dict;
    }

    private static string? GetValue(Dictionary<string, string?> dict, string key) =>
        dict.TryGetValue(key, out var v) ? v : null;

    private static bool HasNonNullValue(Dictionary<string, string?> dict, string key) =>
        dict.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v);

    private static bool? TryGetBool(Dictionary<string, string?> dict, string key)
    {
        if (!dict.TryGetValue(key, out var v) || v is null)
            return null;
        return bool.TryParse(v, out var b) ? b : null;
    }
}
