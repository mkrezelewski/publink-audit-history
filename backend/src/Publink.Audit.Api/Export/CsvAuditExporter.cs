using System.Text;

namespace Publink.Audit.Api.Export;

public sealed record CsvExportRow(
    string DatePolish,
    string Actor,
    string DocumentNumber,
    string DocumentTitle,
    string ActionLabel,
    string Summary,
    string ObjectLabel,
    string FieldLabel,
    string Before,
    string After);

public sealed record CsvExportMetadata(
    string OrganizationDisplayName,
    Guid OrganizationId,
    string GeneratedAtPolish,
    string ActiveFiltersDescription,
    bool Truncated);

public static class CsvAuditExporter
{
    private static readonly char[] DangerousLeadingChars = ['=', '+', '-', '@', '\t', '\r', '\n', '|'];
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Neutralizes CSV Formula Injection BEFORE RFC 4180 quoting.
    /// Protects against leading formula chars, leading whitespace + formula char, and embedded newlines.
    /// </summary>
    public static string SanitizeAndQuoteCell(string? rawValue)
    {
        var value = rawValue ?? string.Empty;

        // Flatten embedded newlines to single spaces to prevent multiline formula injection (\n=HYPERLINK...)
        value = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');

        if (value.Length > 0)
        {
            var firstChar = value[0];
            var trimmedStart = value.TrimStart();
            var firstNonWhite = trimmedStart.Length > 0 ? trimmedStart[0] : '\0';

            if (DangerousLeadingChars.Contains(firstChar) || (firstNonWhite != '\0' && DangerousLeadingChars.Contains(firstNonWhite)))
            {
                value = "'" + value;
            }
        }

        // Always quote RFC 4180 and escape inner quotes
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string BuildRow(params string?[] cells) =>
        string.Join(';', cells.Select(SanitizeAndQuoteCell));

    public static async Task WriteCsvAsync(
        Stream output,
        CsvExportMetadata metadata,
        IEnumerable<CsvExportRow> rows,
        CancellationToken cancellationToken)
    {
        await output.WriteAsync(Utf8Bom, cancellationToken);

        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 16_384, leaveOpen: true)
        {
            NewLine = "\r\n"
        };

        // Strict RFC 4180: Row 1 is always the column header row (uniform column count across all rows,
        // compatible with Excel AutoFilter, Apple Numbers, LibreOffice Calc, and CSV parsers).
        await writer.WriteLineAsync(BuildRow(
            "Data i godzina (czas polski)",
            "Użytkownik",
            "Dokument / Numer umowy",
            "Przedmiot / Kontekst",
            "Akcja",
            "Opis operacji",
            "Obiekt",
            "Pole",
            "Było",
            "Po zmianie",
            "Urząd",
            "Wygenerowano (czas polski)"));

        var orgColumnValue = $"{metadata.OrganizationDisplayName} ({metadata.OrganizationId})";

        foreach (var r in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(BuildRow(
                r.DatePolish,
                r.Actor,
                r.DocumentNumber,
                r.DocumentTitle,
                r.ActionLabel,
                r.Summary,
                r.ObjectLabel,
                r.FieldLabel,
                r.Before,
                r.After,
                orgColumnValue,
                metadata.GeneratedAtPolish));
        }

        await writer.FlushAsync(cancellationToken);
    }
}
