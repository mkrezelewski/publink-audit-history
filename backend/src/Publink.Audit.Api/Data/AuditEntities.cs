namespace Publink.Audit.Api.Data;

public sealed class AuditLogEntity
{
    public int Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? UserId { get; set; }
    public string? UserEmail { get; set; }
    public int Type { get; set; }
    public int EntityType { get; set; }
    public DateTime CreatedDate { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? AffectedColumns { get; set; }
    public string? PrimaryKey { get; set; }
    public Guid? EntityId { get; set; }
    public Guid? ParentId { get; set; }
    public Guid? CorrelationId { get; set; }
}

public sealed class DocumentHeaderEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public string? Number { get; set; }
    public string? InternalNumber { get; set; }
    public short DocumentType { get; set; }
    public string? Subject { get; set; }
    public decimal? ContractGrossValue { get; set; }
    public decimal? ContractNetValue { get; set; }
    public Guid? ParentId { get; set; }
    public DateTime? DeletedDate { get; set; }
    public DateOnly? TerminationDate { get; set; }
    public Guid? ContractorId { get; set; }
    public short? ApprovalStatus { get; set; }
}

public sealed class ContractorEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public string? Name { get; set; }
    public string? TaxNumber { get; set; }
}

public sealed class OrganizationSettingEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public string? BuyerName { get; set; }
}

public sealed class FileRecordEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public short? ParentType { get; set; }
}

public sealed class InvoiceRecordEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid? DocumentId { get; set; }
    public string? Number { get; set; }
}
