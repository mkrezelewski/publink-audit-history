using System.Text.Json.Serialization;

namespace Publink.Audit.Api.Domain;

public enum RawAuditType
{
    Unknown = 0,
    Added = 1,
    Deleted = 2,
    Modified = 3
}

public enum RawEntityType
{
    Unknown = 0,
    ContractHeaderEntity = 1,
    AnnexHeaderEntity = 2,
    AnnexChangeEntity = 3,
    FileEntity = 4,
    InvoiceEntity = 5,
    PaymentScheduleEntity = 6,
    ContractFundingEntity = 7,
    Representative = 8,
    Contractor = 9,
    DocumentRepresentative = 10,
    Tag = 11,
    TagAssignment = 12,
    TagRelation = 13,
    Obligations = 14,
    CruPublications = 15,
    ContractChange = 16,
    Disclosure = 17,
    DocumentBudgetPosition = 18,
    DocumentApprovalEvent = 19,
    ApprovalFlow = 20,
    DocumentTemplate = 22
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuditAction
{
    Added,
    Modified,
    Deleted,
    Restored,
    CruPublished,
    CruWithdrawn,
    Approved
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConsistencyStatus
{
    Complete,
    Partial,
    Pending,
    Compensated
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocumentStatusCode
{
    Active,
    Inactive,
    Deleted,
    Draft,
    Other
}

public static class AuditObjectTypes
{
    public const string Contract = "Contract";
    public const string Annex = "Annex";
    public const string AnnexChange = "AnnexChange";
    public const string File = "File";
    public const string Invoice = "Invoice";
    public const string PaymentSchedule = "PaymentSchedule";
    public const string ContractFunding = "ContractFunding";
    public const string Obligation = "Obligation";
    public const string CruPublication = "CruPublication";
    public const string ContractChange = "ContractChange";
    public const string Disclosure = "Disclosure";
    public const string BudgetPosition = "BudgetPosition";
    public const string ApprovalEvent = "ApprovalEvent";
    public const string Other = "Other";
}

public static class AuditCategories
{
    public const string All = "all";
    public const string Financial = "financial";
    public const string Deleted = "deleted";
    public const string Annex = "annex";
    public const string Dates = "dates";
    public const string Cru = "cru";

    public static readonly HashSet<string> Valid = new(StringComparer.OrdinalIgnoreCase)
    {
        All, Financial, Deleted, Annex, Dates, Cru
    };
}
