using System.Globalization;
using Publink.Audit.Api.Domain;
using Publink.Audit.Api.Export;
using Publink.Audit.Api.Queries;

namespace Publink.Audit.Api.Endpoints;

public static class AuditEndpoints
{
    private const int MaxSearchLength = 200;
    private const int MaxDateSpanDays = 1096;
    private const int MinAllowedYear = 2000;
    private const int MaxAllowedYear = 2100;
    private const int MaxPage = 10_000;
    private const int MaxPageSize = 100;

    public static void MapAuditEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/organizations", async (
            IAuditQueryService service,
            IConfiguration config,
            IHostEnvironment env,
            CancellationToken ct) =>
        {
            var configuredFlag = config.GetValue<bool?>("Features:AllowOrgDiscovery");
            var allowDiscovery = configuredFlag ?? env.IsDevelopment();
            // In Development with default appsettings.json (false), allow unless explicitly overridden in env/tests
            if (configuredFlag == false && env.IsDevelopment() && config["Features:AllowOrgDiscoveryOverride"] is null)
                allowDiscovery = true;

            if (!allowDiscovery)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Brak dostępu",
                    detail: "Lista organizacji jest dostępna wyłącznie w trybie deweloperskim.");
            }

            var orgs = await service.GetOrganizationsAsync(ct);
            return Results.Ok(orgs);
        });

        api.MapGet("/audit/operations", async (
            string? organizationId,
            string? from,
            string? to,
            string? category,
            string? search,
            bool? hideSystem,
            int? page,
            int? pageSize,
            IAuditQueryService service,
            CancellationToken ct) =>
        {
            var (parsed, error) = ValidateOperationsParams(organizationId, from, to, category, search, hideSystem, page, pageSize);
            if (error is not null)
                return error;

            var result = await service.GetOperationsAsync(parsed!, ct);
            return Results.Ok(result);
        });

        api.MapGet("/audit/documents", async (
            string? organizationId,
            string? from,
            string? to,
            string? category,
            string? search,
            bool? hideSystem,
            int? page,
            int? pageSize,
            IAuditQueryService service,
            CancellationToken ct) =>
        {
            var (parsed, error) = ValidateOperationsParams(organizationId, from, to, category, search, hideSystem, page, pageSize);
            if (error is not null)
                return error;

            var result = await service.GetAuditedDocumentsAsync(parsed!, ct);
            return Results.Ok(result);
        });

        api.MapGet("/audit/documents/{documentId}/timeline", async (
            string documentId,
            string? organizationId,
            string? category,
            IAuditQueryService service,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(documentId, out var parsedDocId) || parsedDocId == Guid.Empty)
                return BadRequest("Nieprawidłowy identyfikator dokumentu.");

            if (!TryParseOrganizationId(organizationId, out var orgId))
                return BadRequest("Wybierz urząd z listy u góry ekranu, aby wyświetlić historię umowy.");

            var cat = string.IsNullOrWhiteSpace(category) ? AuditCategories.All : category.Trim().ToLowerInvariant();
            if (!AuditCategories.Valid.Contains(cat))
                return BadRequest("Wybrano nieobsługiwaną kategorię filtrowania.");

            var timeline = await service.GetDocumentTimelineAsync(orgId, parsedDocId, cat, ct);
            if (timeline is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Nie znaleziono dokumentu",
                    detail: "Nie znaleziono historii dla tej umowy w wybranym urzędzie.");
            }

            return Results.Ok(timeline);
        });

        api.MapGet("/audit/export/csv", async (
            string? organizationId,
            string? documentId,
            string? from,
            string? to,
            string? category,
            string? search,
            bool? hideSystem,
            IAuditQueryService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var (parsed, error) = ValidateOperationsParams(organizationId, from, to, category, search, hideSystem, 1, 20);
            if (error is not null)
                return error;

            Guid? parsedDocId = null;
            if (!string.IsNullOrWhiteSpace(documentId))
            {
                if (!Guid.TryParse(documentId, out var dId) || dId == Guid.Empty)
                    return BadRequest("Nieprawidłowy identyfikator dokumentu.");
                parsedDocId = dId;
            }

            var exportData = await service.GetExportDataAsync(parsed!, parsedDocId, ct);
            if (exportData is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Nie znaleziono dokumentu",
                    detail: "Nie znaleziono historii dla tej umowy w wybranym urzędzie.");
            }

            var (metadata, rows) = exportData.Value;
            var orgPrefix = parsed!.OrganizationId.ToString("N")[..8];
            var stamp = WarsawTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            var safeFileName = $"historia-zmian-rio-{orgPrefix}-{stamp}.csv";

            http.Response.ContentType = "text/csv; charset=utf-8";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"{safeFileName}\"";
            if (metadata.Truncated)
                http.Response.Headers["X-Export-Truncated"] = "true";

            await CsvAuditExporter.WriteCsvAsync(http.Response.Body, metadata, rows, ct);
            return Results.Empty;
        }).RequireRateLimiting("csv-export");
    }

    private static (OperationsQueryParams? Params, IResult? Error) ValidateOperationsParams(
        string? organizationId,
        string? from,
        string? to,
        string? category,
        string? search,
        bool? hideSystem,
        int? page,
        int? pageSize)
    {
        if (!TryParseOrganizationId(organizationId, out var orgId))
            return (null, BadRequest("Wybierz urząd z listy u góry ekranu, aby wyświetlić dziennik zmian."));

        DateOnly? fromDate = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
                || f.Year < MinAllowedYear || f.Year > MaxAllowedYear)
                return (null, BadRequest($"Data początkowa musi być w formacie RRRR-MM-DD (lata {MinAllowedYear}–{MaxAllowedYear})."));
            fromDate = f;
        }

        DateOnly? toDate = null;
        if (!string.IsNullOrWhiteSpace(to))
        {
            if (!DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                || t.Year < MinAllowedYear || t.Year > MaxAllowedYear)
                return (null, BadRequest($"Data końcowa musi być w formacie RRRR-MM-DD (lata {MinAllowedYear}–{MaxAllowedYear})."));
            toDate = t;
        }

        if (fromDate.HasValue && toDate.HasValue)
        {
            if (fromDate.Value > toDate.Value)
                return (null, BadRequest("Data początkowa nie może być późniejsza niż data końcowa."));
            if (toDate.Value.DayNumber - fromDate.Value.DayNumber > MaxDateSpanDays)
                return (null, BadRequest($"Maksymalny zakres raportu to {MaxDateSpanDays} dni (ok. 3 lata budżetowe)."));
        }

        var cat = string.IsNullOrWhiteSpace(category) ? AuditCategories.All : category.Trim().ToLowerInvariant();
        if (!AuditCategories.Valid.Contains(cat))
            return (null, BadRequest("Wybrano nieobsługiwaną kategorię filtrowania."));

        string? cleanSearch = null;
        if (search is not null)
        {
            var trimmed = search.Trim();
            if (trimmed.Length > MaxSearchLength)
                return (null, BadRequest($"Fraza wyszukiwania może mieć maksymalnie {MaxSearchLength} znaków."));
            if (trimmed.Any(c => char.IsControl(c)))
                return (null, BadRequest("Fraza wyszukiwania zawiera niedozwolone znaki kontrolne."));
            if (trimmed.Length > 0)
                cleanSearch = trimmed;
        }

        var p = page ?? 1;
        if (p < 1 || p > MaxPage)
            return (null, BadRequest($"Numer strony musi być w zakresie 1–{MaxPage}."));

        var ps = pageSize ?? 20;
        if (ps < 1 || ps > MaxPageSize)
            return (null, BadRequest($"Liczba wyników na stronie musi być w zakresie 1–{MaxPageSize}."));

        return (new OperationsQueryParams(orgId, fromDate, toDate, cat, cleanSearch, hideSystem ?? false, p, ps), null);
    }

    private static bool TryParseOrganizationId(string? raw, out Guid orgId) =>
        Guid.TryParse(raw, out orgId) && orgId != Guid.Empty;

    private static IResult BadRequest(string detail) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Nieprawidłowe parametry zapytania",
            detail: detail);
}
