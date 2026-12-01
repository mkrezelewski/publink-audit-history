using Publink.Audit.Api.Domain;

namespace Publink.Audit.Tests;

public sealed class AuditDomainRulesTests
{
    // UT-01..UT-12: Action classification
    [Fact]
    public void UT01_Added_Contract_ReturnsAdded()
    {
        var (action, label) = AuditDomainRules.ResolveAction(1, 1, null, null, "{\"Number\":\"UM/1\"}");
        Assert.Equal(AuditAction.Added, action);
        Assert.Equal("Dodano", label);
    }

    [Fact]
    public void UT02_Modified_WithoutDeletedDate_ReturnsModified()
    {
        var (action, label) = AuditDomainRules.ResolveAction(3, 1, "[\"ContractGrossValue\"]", "{\"ContractGrossValue\":100}", "{\"ContractGrossValue\":200}");
        Assert.Equal(AuditAction.Modified, action);
        Assert.Equal("Zmieniono", label);
    }

    [Fact]
    public void UT03_HardDelete_ReturnsDeleted()
    {
        var (action, label) = AuditDomainRules.ResolveAction(2, 6, null, "{\"PaymentValue\":500}", null);
        Assert.Equal(AuditAction.Deleted, action);
        Assert.Equal("Usunięto", label);
    }

    [Fact]
    public void UT04_SoftDelete_NullToDate_ReturnsDeleted()
    {
        var (action, label) = AuditDomainRules.ResolveAction(
            3, 1, "[\"DeletedDate\"]",
            "{\"DeletedDate\":null}",
            "{\"DeletedDate\":\"2025-12-03T09:11:00Z\"}");
        Assert.Equal(AuditAction.Deleted, action);
        Assert.Equal("Usunięto", label);
    }

    [Fact]
    public void UT05_SoftDelete_MissingOldKey_ReturnsDeleted()
    {
        var (action, _) = AuditDomainRules.ResolveAction(
            3, 1, "[\"DeletedDate\"]",
            "{}",
            "{\"DeletedDate\":\"2025-12-03T09:11:00Z\"}");
        Assert.Equal(AuditAction.Deleted, action);
    }

    [Fact]
    public void UT06_Restore_DateToNull_ReturnsRestored()
    {
        var (action, label) = AuditDomainRules.ResolveAction(
            3, 1, "[\"DeletedDate\"]",
            "{\"DeletedDate\":\"2025-08-19T13:10:00Z\"}",
            "{\"DeletedDate\":null}");
        Assert.Equal(AuditAction.Restored, action);
        Assert.Equal("Przywrócono", label);
    }

    [Fact]
    public void UT07_DeletedDate_DateToAnotherDate_ReturnsModified()
    {
        var (action, _) = AuditDomainRules.ResolveAction(
            3, 1, "[\"DeletedDate\"]",
            "{\"DeletedDate\":\"2025-01-01T10:00:00Z\"}",
            "{\"DeletedDate\":\"2025-01-02T10:00:00Z\"}");
        Assert.Equal(AuditAction.Modified, action);
    }

    [Fact]
    public void UT08_CruAdded_ReturnsCruPublished()
    {
        var (action, label) = AuditDomainRules.ResolveAction(1, 15, null, null, "{}");
        Assert.Equal(AuditAction.CruPublished, action);
        Assert.Equal("Opublikowano w CRU", label);
    }

    [Theory]
    [InlineData("[\"PublishedAt\"]")]
    [InlineData("[\"CruSystemNumber\"]")]
    public void UT09_CruModifiedPublishedFields_ReturnsCruPublished(string affected)
    {
        var (action, _) = AuditDomainRules.ResolveAction(3, 15, affected, "{}", "{}");
        Assert.Equal(AuditAction.CruPublished, action);
    }

    [Fact]
    public void UT10_CruWithdrawn_FalseToTrue_ReturnsCruWithdrawn()
    {
        var (action, label) = AuditDomainRules.ResolveAction(
            3, 15, "[\"IsWithdrawn\"]",
            "{\"IsWithdrawn\":false}",
            "{\"IsWithdrawn\":true}");
        Assert.Equal(AuditAction.CruWithdrawn, action);
        Assert.Equal("Wycofano z CRU", label);
    }

    [Fact]
    public void UT11_CruWithdrawn_TrueToFalse_ReturnsModified()
    {
        var (action, _) = AuditDomainRules.ResolveAction(
            3, 15, "[\"IsWithdrawn\"]",
            "{\"IsWithdrawn\":true}",
            "{\"IsWithdrawn\":false}");
        Assert.Equal(AuditAction.Modified, action);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void UT12_ApprovalEvent_ReturnsApproved(int rawType)
    {
        var (action, label) = AuditDomainRules.ResolveAction(rawType, 19, null, null, "{}");
        Assert.Equal(AuditAction.Approved, action);
        Assert.Equal("Zaakceptowano", label);
    }

    // UT-13..UT-20: Noise, fallback, JSON resilience, GUIDs, system actors
    [Fact]
    public void UT13_TypeZero_IsNoise()
    {
        Assert.True(AuditDomainRules.IsNoise(0, 1, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(20)]
    [InlineData(22)]
    public void UT14_DictionaryEntities_AreNoise(int entityType)
    {
        Assert.True(AuditDomainRules.IsNoise(1, entityType, Guid.NewGuid()));
    }

    [Fact]
    public void UT14b_UnknownWithoutParent_IsNoise()
    {
        Assert.True(AuditDomainRules.IsNoise(1, 0, null));
        Assert.False(AuditDomainRules.IsNoise(1, 0, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(-1)]
    public void UT15_UnknownOrFutureEntityType_SafeFallback(int entityType)
    {
        var (objType, objLabel) = AuditDomainRules.ResolveObjectType(entityType);
        Assert.Equal(AuditObjectTypes.Other, objType);
        Assert.Equal("Inny dokument", objLabel);
    }

    [Fact]
    public void UT17_BrokenOrDeepJson_GracefulDegradation()
    {
        var deepJson = new string('[', 30) + new string(']', 30);
        var changes = AuditDomainRules.ExtractFieldChanges(3, 1, AuditAction.Modified, "{broken", deepJson, null);
        Assert.Empty(changes);
    }

    [Fact]
    public void UT18_CruPayloads_ReplacedWithPlainPolishLabel()
    {
        var bigJson = "{\"SentPayload\":\"" + new string('x', 5000) + "\",\"CruDetailsPayload\":\"{}\"}";
        var changes = AuditDomainRules.ExtractFieldChanges(
            3, 15, AuditAction.CruPublished,
            "[\"SentPayload\",\"CruDetailsPayload\"]",
            null, bigJson);

        var single = Assert.Single(changes);
        Assert.Equal("Zaktualizowano dane wysłane do CRU", single.After);
        Assert.DoesNotContain("xxx", single.After);
    }

    [Fact]
    public void UT19_GuidResolution_ContractorsAndExternalIds()
    {
        var knownContractor = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var unknownContractor = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var ordererId = Guid.Parse("a1b2c3d4-0000-0000-0000-000000000001");

        var contractors = new Dictionary<Guid, string> { [knownContractor] = "Bud-Drog Sp. z o.o." };

        Assert.Equal("Bud-Drog Sp. z o.o.", AuditDomainRules.FormatValue("ContractorId", knownContractor.ToString(), contractors));
        Assert.Equal("Podmiot zewnętrzny (ref. aaaaaaaa)", AuditDomainRules.FormatValue("ContractorId", unknownContractor.ToString(), contractors));
        Assert.Equal("Podmiot zewnętrzny (ref. a1b2c3d4)", AuditDomainRules.FormatValue("OrdererId", ordererId.ToString(), contractors));
    }

    [Theory]
    [InlineData("System — aktualizacja automatyczna", true)]
    [InlineData("System — przejęte z CRU", true)]
    [InlineData("System", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("a.kowalska@gmina.example.pl", false)]
    [InlineData("jkowalski", false)] // Human login without @ must NOT be hidden!
    public void UT20_SystemActorDetection_NullSafeAndHumanSafe(string? email, bool expectedSystem)
    {
        Assert.Equal(expectedSystem, AuditDomainRules.IsSystemActor(email));
    }

    // UT-21..UT-25: Categories
    [Fact]
    public void UT21_MultiLabelCategories_AnnexFinancialDates()
    {
        var cats = AuditDomainRules.ClassifyCategories(
            (int)RawEntityType.AnnexChangeEntity,
            AuditAction.Modified,
            "[\"ContractGrossValue\",\"ExecutionDate\"]",
            isViaAnnex: true);

        Assert.Contains(AuditCategories.Financial, cats);
        Assert.Contains(AuditCategories.Annex, cats);
        Assert.Contains(AuditCategories.Dates, cats);
    }

    [Fact]
    public void UT22_FinancialCategory_ByEntityOrByField()
    {
        var byEntity = AuditDomainRules.ClassifyCategories((int)RawEntityType.PaymentScheduleEntity, AuditAction.Added, null, false);
        var byField = AuditDomainRules.ClassifyCategories((int)RawEntityType.ContractHeaderEntity, AuditAction.Modified, "[\"FundsSecured\"]", false);

        Assert.Contains(AuditCategories.Financial, byEntity);
        Assert.Contains(AuditCategories.Financial, byField);
    }

    [Fact]
    public void UT23_DeletedCategory_NotSetForRestored()
    {
        var deletedCats = AuditDomainRules.ClassifyCategories(1, AuditAction.Deleted, "[\"DeletedDate\"]", false);
        var restoredCats = AuditDomainRules.ClassifyCategories(1, AuditAction.Restored, "[\"DeletedDate\"]", false);

        Assert.Contains(AuditCategories.Deleted, deletedCats);
        Assert.DoesNotContain(AuditCategories.Deleted, restoredCats);
    }

    [Fact]
    public void UT24_CruCategory_IncludesDisclosure()
    {
        var cats = AuditDomainRules.ClassifyCategories((int)RawEntityType.Disclosure, AuditAction.Added, null, false);
        Assert.Contains(AuditCategories.Cru, cats);
    }

    [Fact]
    public void UT25_PlainFileUpload_HasNoSpecialCategory()
    {
        var cats = AuditDomainRules.ClassifyCategories((int)RawEntityType.FileEntity, AuditAction.Added, "[\"Name\"]", false);
        Assert.Empty(cats);
    }

    [Fact]
    public void Regression_HardDeleteApprovalEvent_ReturnsDeletedNotApproved()
    {
        var (action, _) = AuditDomainRules.ResolveAction(2, (int)RawEntityType.DocumentApprovalEvent, null, "{}", null);
        Assert.Equal(AuditAction.Deleted, action);
    }

    [Fact]
    public void Regression_DateOnlyWithT000000_DoesNotShiftTimezone()
    {
        var formatted = AuditDomainRules.FormatValue("ConclusionDate", "2025-12-03T00:00:00");
        Assert.Equal("03.12.2025", formatted);
    }

    [Fact]
    public void Regression_DisclosureRedactsSensitiveComment()
    {
        var changes = AuditDomainRules.ExtractFieldChanges(
            1, (int)RawEntityType.Disclosure, AuditAction.Added,
            null, null,
            "{\"Scope\":1,\"Basis\":2,\"ExcludingAuthority\":\"Wójt\",\"Comment\":\"PESEL 90010112345\"}");

        Assert.DoesNotContain(changes, c => c.Field.Equals("Comment", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(changes, c => c.Field.Equals("ExcludingAuthority", StringComparison.OrdinalIgnoreCase));
    }
}
