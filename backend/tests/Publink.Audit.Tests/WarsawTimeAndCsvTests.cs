using System.Text;
using Publink.Audit.Api.Domain;
using Publink.Audit.Api.Export;

namespace Publink.Audit.Tests;

public sealed class WarsawTimeAndCsvTests
{
    // UT-26..UT-30: Europe/Warsaw timezone boundaries
    [Fact]
    public void UT26_NewYearsEve_2330Utc_BelongsToNextPolishYear()
    {
        var utcEvent = new DateTime(2025, 12, 31, 23, 30, 0, DateTimeKind.Utc);
        var polish = WarsawTime.ToPolishTime(utcEvent);

        Assert.Equal(2026, polish.Year);
        Assert.Equal(1, polish.Month);
        Assert.Equal(1, polish.Day);
        Assert.Equal(0, polish.Hour);
        Assert.Equal(30, polish.Minute);
        Assert.Equal(TimeSpan.FromHours(1), polish.Offset);

        var (from2025, to2025) = WarsawTime.GetUtcRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
        var (from2026, to2026) = WarsawTime.GetUtcRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        Assert.False(utcEvent >= from2025 && utcEvent < to2025);
        Assert.True(utcEvent >= from2026 && utcEvent < to2026);
    }

    [Fact]
    public void UT27_ExactCetMidnightBoundaries()
    {
        var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
        Assert.Equal(new DateTime(2024, 12, 31, 23, 0, 0, DateTimeKind.Utc), fromUtc);
        Assert.Equal(new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc), toExclusiveUtc);
    }

    [Fact]
    public void UT28_SummerCestOffset()
    {
        var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(new DateOnly(2025, 7, 15), new DateOnly(2025, 7, 15));
        Assert.Equal(new DateTime(2025, 7, 14, 22, 0, 0, DateTimeKind.Utc), fromUtc);
        Assert.Equal(new DateTime(2025, 7, 15, 22, 0, 0, DateTimeKind.Utc), toExclusiveUtc);
    }

    [Fact]
    public void UT29_SpringDstTransition_23HourDay()
    {
        var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(new DateOnly(2025, 3, 30), new DateOnly(2025, 3, 30));
        Assert.Equal(new DateTime(2025, 3, 29, 23, 0, 0, DateTimeKind.Utc), fromUtc);
        Assert.Equal(new DateTime(2025, 3, 30, 22, 0, 0, DateTimeKind.Utc), toExclusiveUtc);
        Assert.Equal(TimeSpan.FromHours(23), toExclusiveUtc!.Value - fromUtc!.Value);
    }

    [Fact]
    public void UT30_AutumnDstTransition_25HourDay()
    {
        var (fromUtc, toExclusiveUtc) = WarsawTime.GetUtcRange(new DateOnly(2025, 10, 26), new DateOnly(2025, 10, 26));
        Assert.Equal(new DateTime(2025, 10, 25, 22, 0, 0, DateTimeKind.Utc), fromUtc);
        Assert.Equal(new DateTime(2025, 10, 26, 23, 0, 0, DateTimeKind.Utc), toExclusiveUtc);
        Assert.Equal(TimeSpan.FromHours(25), toExclusiveUtc!.Value - fromUtc!.Value);
    }

    // UT-31..UT-35: CSV Formula Injection & Structure
    [Theory]
    [InlineData("=SUM(A1)", "\"'=SUM(A1)\"")]
    [InlineData("+cmd|' /C calc'!A0", "\"'+cmd|' /C calc'!A0\"")]
    [InlineData("-1+1", "\"'-1+1\"")]
    [InlineData("@SUM(1+1)", "\"'@SUM(1+1)\"")]
    [InlineData("\t=1+1", "\"'\t=1+1\"")]
    [InlineData("|calc", "\"'|calc\"")]
    public void UT31_FormulaPrefixes_AreNeutralizedBeforeQuoting(string input, string expected)
    {
        Assert.Equal(expected, CsvAuditExporter.SanitizeAndQuoteCell(input));
    }

    [Theory]
    [InlineData("  =1+1")]
    [InlineData("   +cmd")]
    [InlineData(" \t=HYPERLINK(\"http://evil\")")]
    public void UT32_LeadingWhitespaceBeforeFormula_IsNeutralized(string input)
    {
        var result = CsvAuditExporter.SanitizeAndQuoteCell(input);
        Assert.StartsWith("\"'", result);
    }

    [Fact]
    public void UT33_MultilineFormulaInjection_FlattenedAndQuoted()
    {
        var result = CsvAuditExporter.SanitizeAndQuoteCell("Remont drogi\n=HYPERLINK(\"http://evil\")");
        Assert.DoesNotContain("\n", result);
        Assert.DoesNotContain("\r", result);
        Assert.StartsWith("\"", result);
        Assert.EndsWith("\"", result);
    }

    [Fact]
    public async Task UT34_UT35_CsvExport_HasBom_UniformColumns_SanitizesOrg_PreservesPolishChars()
    {
        using var ms = new MemoryStream();
        var meta = new CsvExportMetadata(
            "=Urząd Gminy Łabowa",
            Guid.Parse("cc568fae-78c2-4a8b-a6c6-b491dacf3840"),
            "01.12.2026, 09:30",
            "Od=początek",
            Truncated: false);

        var rows = new[]
        {
            new CsvExportRow(
                "18.11.2025, 14:22", "a.kowalska@gmina.example.pl",
                "UM/2025/042", "Umowa; \"A\" — ąćęłńóśźż",
                "Zmieniono", "Zmieniono wartość brutto", "Umowa",
                "Wartość brutto", "120\u00A0000,00\u00A0zł", "145\u00A0000,00\u00A0zł")
        };

        await CsvAuditExporter.WriteCsvAsync(ms, meta, rows, CancellationToken.None);
        var bytes = ms.ToArray();

        // UT-35: UTF-8 BOM
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length); // Strict RFC 4180: Row 1 = header, Row 2 = data
        Assert.StartsWith("\"Data i godzina (czas polski)\";\"Użytkownik\";", lines[0]);
        Assert.Contains("\"Umowa; \"\"A\"\" — ąćęłńóśźż\"", lines[1]); // RFC 4180 escaping + Polish chars
        Assert.Contains("\"'=Urząd Gminy Łabowa (cc568fae-78c2-4a8b-a6c6-b491dacf3840)\"", lines[1]); // Formula injection in org metadata neutralized!
    }
}
