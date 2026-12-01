using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Publink.Audit.Api.Data;
using Publink.Audit.Api.Endpoints;
using Publink.Audit.Api.Queries;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173", "http://127.0.0.1:5173"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("GET")
              .WithHeaders("Accept", "Content-Type")
              .WithExposedHeaders("Content-Disposition", "X-Export-Truncated");
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json";
        context.HttpContext.Response.Headers.CacheControl = "no-store, private";
        context.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
        await Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Zbyt wiele równoczesnych eksportów",
            detail: "Trwa generowanie innych raportów. Spróbuj ponownie za kilka sekund."
        ).ExecuteAsync(context.HttpContext);
    };
    options.AddConcurrencyLimiter("csv-export", limiter =>
    {
        limiter.PermitLimit = 3;
        limiter.QueueLimit = 2;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

builder.Services.AddScoped<ITenantContext, TenantContext>();

var connString = builder.Configuration.GetConnectionString("RekrutacjaDb");
builder.Services.AddDbContext<AuditReadDbContext>(options =>
{
    options.UseSqlServer(connString, sql =>
    {
        sql.CommandTimeout(30);
        sql.EnableRetryOnFailure(maxRetryCount: 2, maxRetryDelay: TimeSpan.FromSeconds(3), errorNumbersToAdd: null);
    });
    // Explicitly never enable sensitive data logging or detailed errors
});

builder.Services.AddScoped<IAuditQueryService, AuditQueryService>();

var app = builder.Build();

// Global RFC 7807 ProblemDetails exception handler (never leaks SQL / stack trace)
app.UseExceptionHandler(exceptionApp =>
{
    exceptionApp.Run(async context =>
    {
        if (context.Response.HasStarted)
            return;

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/problem+json";
        context.Response.Headers.CacheControl = "no-store, private";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";

        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        var exFeature = context.Features.Get<IExceptionHandlerFeature>();
        if (exFeature?.Error is not null)
        {
            // Log exception type and traceId only (avoid logging PII from query strings)
            logger.LogError(exFeature.Error, "Unhandled exception on {Path} (TraceId: {TraceId})",
                context.Request.Path.Value, context.TraceIdentifier);
        }

        await Results.Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Wystąpił błąd serwera",
            detail: "Nie udało się pobrać danych. Odśwież stronę lub spróbuj ponownie za chwilę.",
            extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier }
        ).ExecuteAsync(context);
    });
});

// Optional HTTP Basic Auth gate for hosted demo environments (disabled when DemoAuth:Password is empty)
var demoAuthPassword = app.Configuration["DemoAuth:Password"];
var demoAuthUsername = app.Configuration["DemoAuth:Username"];
if (string.IsNullOrWhiteSpace(demoAuthUsername))
    demoAuthUsername = "publink";

if (!string.IsNullOrWhiteSpace(demoAuthPassword))
{
    var expectedUserBytes = Encoding.UTF8.GetBytes(demoAuthUsername);
    var expectedPassBytes = Encoding.UTF8.GetBytes(demoAuthPassword);

    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return Task.CompletedTask;
        });

        var authorized = false;
        var authHeader = context.Request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var raw = Encoding.UTF8.GetString(Convert.FromBase64String(authHeader["Basic ".Length..].Trim()));
                var sep = raw.IndexOf(':');
                if (sep >= 0)
                {
                    var userBytes = Encoding.UTF8.GetBytes(raw[..sep]);
                    var passBytes = Encoding.UTF8.GetBytes(raw[(sep + 1)..]);
                    authorized =
                        userBytes.Length == expectedUserBytes.Length
                        && passBytes.Length == expectedPassBytes.Length
                        && CryptographicOperations.FixedTimeEquals(userBytes, expectedUserBytes)
                        && CryptographicOperations.FixedTimeEquals(passBytes, expectedPassBytes);
                }
            }
            catch (FormatException)
            {
                authorized = false;
            }
        }

        if (!authorized)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"Publink Audit Demo\", charset=\"UTF-8\"";
            context.Response.Headers.CacheControl = "no-store, private";
            await context.Response.WriteAsync("Authentication required.");
            return;
        }

        await next();
    });
}

// Ensure security headers on all /api/* responses (including validation errors, 403, 404, 429)
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store, private";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Task.CompletedTask;
        });
    }
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("Frontend");
app.UseRateLimiter();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapAuditEndpoints();

// Serve SPA index.html for client-side routes when wwwroot/index.html is bundled (Docker/Cloud Run)
if (!string.IsNullOrEmpty(app.Environment.WebRootPath)
    && File.Exists(Path.Combine(app.Environment.WebRootPath, "index.html")))
{
    app.MapFallback("{*path:nonfile}", async context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(Path.Combine(app.Environment.WebRootPath, "index.html"));
    });
}

app.Run();

public partial class Program { }
