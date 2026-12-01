using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Publink.Audit.Api.Domain;
using Publink.Audit.Api.Export;
using Publink.Audit.Api.Queries;

namespace Publink.Audit.Tests;

public sealed class ApiValidationAdversarialTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private static readonly Guid ValidOrg = Guid.Parse("cc568fae-78c2-4a8b-a6c6-b491dacf3840");

    public ApiValidationAdversarialTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAuditQueryService>();
                services.AddScoped<IAuditQueryService, StubAuditQueryService>();
            });
        });
        _client = _factory.CreateClient();
    }

    [Theory]
    [InlineData("/api/audit/operations")]
    [InlineData("/api/audit/operations?organizationId=")]
    [InlineData("/api/audit/operations?organizationId=00000000-0000-0000-0000-000000000000")]
    [InlineData("/api/audit/operations?organizationId=not-a-guid")]
    [InlineData("/api/audit/export/csv")]
    [InlineData("/api/audit/documents/00000000-0000-0000-0000-000000000000/timeline?organizationId=cc568fae-78c2-4a8b-a6c6-b491dacf3840")]
    public async Task API07_InvalidOrMissingOrganizationId_Returns400ProblemDetails(string url)
    {
        var resp = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task API11_ReversedDateRange_Returns400()
    {
        var resp = await _client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}&from=2025-12-31&to=2025-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Theory]
    [InlineData("2025-02-30", "2025-03-01")]
    [InlineData("31.12.2025", "2026-01-01")]
    [InlineData("0001-01-01", "0001-01-02")]
    [InlineData("9999-12-30", "9999-12-31")]
    [InlineData("2020-01-01", "2026-12-31")] // > 1096 days
    public async Task API12_InvalidDatesOrSpan_Returns400(string from, string to)
    {
        var resp = await _client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}&from={from}&to={to}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Regression_TimelineWithNonGuidDocumentId_Returns400ProblemDetails()
    {
        var resp = await _client.GetAsync($"/api/audit/documents/not-a-guid/timeline?organizationId={ValidOrg}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("page=10001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=-5")]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=50000")]
    public async Task API13_API15_InvalidPagination_Returns400(string queryPart)
    {
        var resp = await _client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}&{queryPart}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task API19_ExcessivelyLongSearch_Returns400()
    {
        var longSearch = new string('a', 201);
        var resp = await _client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}&search={longSearch}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("1")]
    [InlineData("financial,deleted")]
    public async Task API20_UnknownCategory_Returns400(string cat)
    {
        var resp = await _client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}&category={cat}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task API21_MissingDocumentInOrg_Returns404Not403()
    {
        var foreignDoc = Guid.NewGuid();
        var resp = await _client.GetAsync($"/api/audit/documents/{foreignDoc}/timeline?organizationId={ValidOrg}");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task API24_MutatingHttpMethods_Return405()
    {
        var postResp = await _client.PostAsync($"/api/audit/operations?organizationId={ValidOrg}", null);
        var delResp = await _client.DeleteAsync($"/api/audit/operations?organizationId={ValidOrg}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, postResp.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delResp.StatusCode);
    }

    [Fact]
    public async Task API22_CsvExportWithZeroRows_HasBomMetadataAndSafeHeaders()
    {
        var resp = await _client.GetAsync($"/api/audit/export/csv?organizationId={ValidOrg}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/csv", resp.Content.Headers.ContentType?.MediaType);
        Assert.Contains("attachment; filename=\"historia-zmian-rio-cc568fae-", resp.Content.Headers.ContentDisposition?.ToString());
        Assert.Contains("no-store", resp.Headers.CacheControl?.ToString());

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
    }

    [Fact]
    public async Task API26_DemoBasicAuthGate_EnforcesCredentialsAndAllowsHealth()
    {
        await using var authFactory = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("DemoAuth:Username", "publink");
            b.UseSetting("DemoAuth:Password", "TestSecret123!");
        });
        using var client = authFactory.CreateClient();

        // /health must remain accessible for Cloud Run probes
        var healthResp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        // Missing auth -> 401 + WWW-Authenticate
        var unauthResp = await client.GetAsync($"/api/audit/operations?organizationId={ValidOrg}");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
        Assert.Contains("Basic", unauthResp.Headers.WwwAuthenticate.ToString());

        // Wrong password -> 401
        using var wrongReq = new HttpRequestMessage(HttpMethod.Get, $"/api/audit/operations?organizationId={ValidOrg}");
        wrongReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("publink:WrongPass")));
        var wrongResp = await client.SendAsync(wrongReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        // Valid credentials -> 200
        using var okReq = new HttpRequestMessage(HttpMethod.Get, $"/api/audit/operations?organizationId={ValidOrg}");
        okReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("publink:TestSecret123!")));
        var okResp = await client.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
    }

    private sealed class StubAuditQueryService : IAuditQueryService
    {
        public Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrganizationDto>>([]);

        public Task<AuditOperationsResponse> GetOperationsAsync(OperationsQueryParams query, CancellationToken ct) =>
            Task.FromResult(new AuditOperationsResponse(
                query.OrganizationId, WarsawTime.TimeZoneName, query.Page, query.PageSize, 0,
                new AuditKpiDto(0, 0, 0, 0), new CategoryCountsDto(0, 0, 0, 0, 0, 0), []));

        public Task<AuditedDocumentsResponse> GetAuditedDocumentsAsync(OperationsQueryParams query, CancellationToken ct) =>
            Task.FromResult(new AuditedDocumentsResponse(
                query.OrganizationId, WarsawTime.TimeZoneName, query.Page, query.PageSize, 0, []));

        public Task<DocumentTimelineResponse?> GetDocumentTimelineAsync(Guid organizationId, Guid documentId, string category, CancellationToken ct) =>
            Task.FromResult<DocumentTimelineResponse?>(null);

        public Task<(CsvExportMetadata Metadata, IReadOnlyList<CsvExportRow> Rows)?> GetExportDataAsync(OperationsQueryParams query, Guid? documentId, CancellationToken ct) =>
            Task.FromResult<(CsvExportMetadata, IReadOnlyList<CsvExportRow>)?>(
                (new CsvExportMetadata("Urząd Gminy Łabowa", query.OrganizationId, "01.12.2026, 09:30", "brak", false), []));
    }
}
