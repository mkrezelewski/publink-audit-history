using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Publink.Audit.Api.Data;

public interface ITenantContext
{
    Guid? OrganizationId { get; }
    void SetOrganization(Guid organizationId);
}

public sealed class TenantContext : ITenantContext
{
    public Guid? OrganizationId { get; private set; }

    public void SetOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        OrganizationId = organizationId;
    }
}

public sealed class AuditReadDbContext : DbContext
{
    private readonly ITenantContext _tenantContext;

    public AuditReadDbContext(DbContextOptions<AuditReadDbContext> options, ITenantContext tenantContext)
        : base(options)
    {
        _tenantContext = tenantContext;
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }

    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<DocumentHeaderEntity> DocumentHeaders => Set<DocumentHeaderEntity>();
    public DbSet<ContractorEntity> Contractors => Set<ContractorEntity>();
    public DbSet<OrganizationSettingEntity> OrganizationSettings => Set<OrganizationSettingEntity>();
    public DbSet<FileRecordEntity> Files => Set<FileRecordEntity>();
    public DbSet<InvoiceRecordEntity> Invoices => Set<InvoiceRecordEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var utcConverter = new ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v, DateTimeKind.Utc),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        modelBuilder.Entity<AuditLogEntity>(b =>
        {
            b.ToTable("AuditLog", "dbo");
            b.HasKey(x => x.Id);
            b.Property(x => x.CreatedDate).HasConversion(utcConverter);
            // Global Query Filter enforcing strict tenant isolation (fail-closed if tenant not set)
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });

        modelBuilder.Entity<DocumentHeaderEntity>(b =>
        {
            b.ToTable("DocumentHeader", "dbo");
            b.HasKey(x => x.Id);
            b.Property(x => x.ContractGrossValue).HasColumnType("money");
            b.Property(x => x.ContractNetValue).HasColumnType("money");
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });

        modelBuilder.Entity<ContractorEntity>(b =>
        {
            b.ToTable("Contractor", "dbo");
            b.HasKey(x => x.Id);
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });

        modelBuilder.Entity<OrganizationSettingEntity>(b =>
        {
            b.ToTable("OrganizationSettings", "dbo");
            b.HasKey(x => x.Id);
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });

        modelBuilder.Entity<FileRecordEntity>(b =>
        {
            b.ToTable("File", "dbo");
            b.HasKey(x => x.Id);
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });

        modelBuilder.Entity<InvoiceRecordEntity>(b =>
        {
            b.ToTable("Invoice", "dbo");
            b.HasKey(x => x.Id);
            b.HasQueryFilter(x => _tenantContext.OrganizationId != null && x.OrganizationId == _tenantContext.OrganizationId);
        });
    }
}
