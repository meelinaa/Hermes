using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

using FluentValidation;
using Hangfire;
using Hangfire.MySql;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Net.Http.Headers;
using MySqlConnector;
using Serilog;
using Serilog.Enrichers.Span;

using Hermes.Api.Filters;
using Hermes.Api.Middleware;
using Hermes.Api.Validators.Auth;
using Hermes.Application;
using Hermes.Application.Logging;
using Hermes.Application.Options.Common;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Security;

namespace Hermes.Api.Hosting;

/// <summary>
/// Composition root of the REST API: wires adapter modules, interactive use cases, configuration, and the HTTP pipeline services.
/// </summary>
public static class ApiServiceCollectionExtensions
{
    /// <summary>
    /// Registers core API services including Entity Framework DbContext, repositories, application service implementations, and FluentValidation validators.
    /// </summary>
    /// <param name="services">The service collection instance.</param>
    /// <param name="configuration">Application configuration root.</param>
    /// <param name="environment">Hosting environment context.</param>
    public static void AddHermesApiServices(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        string? connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["CONNECTION_STRING"]
            ?? throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection or CONNECTION_STRING.");

        // Outbound adapters (driven side)
        services.AddHermesPersistence(connectionString);
        services.AddHermesSecurityAdapters();
        services.AddHermesHangfireJobAdapters();
        services.AddHermesNewsApiClient();
        Log.Information("Registered infrastructure adapters: persistence, security, Hangfire job adapters, NewsAPI client");

        // Use cases (inbound ports)
        services.AddHermesInteractiveUseCases();
        Log.Information("Registered interactive application use cases");

        // Configuration
        services.AddHermesNewsApiOptions();
        services.AddOptions<HermesSiteUrlsOptions>().BindConfiguration(HermesSiteUrlsOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PaginationOptions>().BindConfiguration(PaginationOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<NewsletterOptions>().BindConfiguration(NewsletterOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<UnsubscribeOptions>()
            .BindConfiguration(UnsubscribeOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{UnsubscribeOptions.SECTION_NAME}:{nameof(UnsubscribeOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();

        services.AddHttpContextAccessor();

        // Hangfire client only: jobs are enqueued here and executed by Hermes.Worker against the same storage.
        services.AddHangfire((sp, config) => config
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(CreateHangfireJobStorage(configuration))
            .UseFilter(new CorrelationIdClientFilter(sp.GetRequiredService<IHttpContextAccessor>()))
            .UseFilter(new HangfireTraceContextClientFilter()));
        Log.Information("Registered Hangfire JobStorage (MySQL) for newsletter scheduler triggers (same DB as Hermes.Worker).");
        services.AddHermesHangfireDashboard();

        services.AddControllers(options =>
            {
                options.Filters.Add<AutoValidationFilter>();
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        // The API description only uses these settings. Without this, it would contain numbers instead of names, e.g. for weekdays.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddValidatorsFromAssemblyContaining<LoginRequestValidator>();
        services.AddHermesJwtAuthentication();
        services.AddHermesOpenApiDocument(configuration);
        Log.Information("Added controllers, JWT authentication, FluentValidation, and OpenAPI services");

        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // The Hermes website forwards its API requests, so it does not need this. Only websites on other addresses do.
        string[] allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

        EnsureProductionAllowedOrigins(allowedOrigins, environment);

        services.AddCors(options =>
        {
            options.AddPolicy("FrontendPolicy", policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    // Lets the frontend read the wait time of 429 responses.
                    .WithExposedHeaders(HeaderNames.RetryAfter);
            });
        });
        Log.Information("Configured CORS with allowed origins: {AllowedOrigins}", string.Join(", ", allowedOrigins));

        services.AddHealthChecks()
            .AddDbContextCheck<HermesDbContext>("database", failureStatus: HealthStatus.Unhealthy, tags: ["ready"]);
        Log.Information("Added health checks: database with 'ready' tag");

        services.AddRequestTimeouts(options =>
        {
            options.AddPolicy("Strict", TimeSpan.FromSeconds(5));
            options.AddPolicy("DataCruncher", TimeSpan.FromMinutes(1));

            options.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromSeconds(30),
                WriteTimeoutResponse = async context =>
                {
                    IProblemDetailsService problemDetailsService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
                    context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
                    await problemDetailsService.WriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = context,
                        ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
                        {
                            Status = StatusCodes.Status504GatewayTimeout,
                            Title = "Gateway Timeout",
                            Detail = "The server took too long to respond."
                        }
                    });
                }
            };
        });

        services.AddHermesForwardedHeaders(configuration);

        bool rateLimitingEnabled = configuration.GetValue("RateLimiting:Enabled", true);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                IProblemDetailsService problemDetailsService = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                {
                    int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }

                await problemDetailsService.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
                    {
                        // There is no default type for this status.
                        Type = "https://tools.ietf.org/html/rfc6585#section-4",
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests.",
                        Detail = "Rate limit exceeded. Please retry later."
                    }
                });
            };

            if (rateLimitingEnabled)
            {
                options.AddPolicy("AuthLoginPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 8, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("AuthRegisterPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 10, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("AuthRefreshPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 30, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("VerifyCodePolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 10, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("VerifyMailPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 8, window: TimeSpan.FromMinutes(1)));

                // The worker also limits the mails per account and address. This only slows down sending many requests.
                options.AddPolicy("PasswordResetMailPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 5, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("PasswordResetPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 10, window: TimeSpan.FromMinutes(1)));

                // As strict as signing in. Otherwise, somebody could guess the password faster with an open session.
                options.AddPolicy("PasswordCheckPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 8, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("SensitiveWritePolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 120, window: TimeSpan.FromMinutes(1)));

                options.AddPolicy("NewsPreviewPolicy", httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 30, window: TimeSpan.FromMinutes(1)));

                // Also limits attempts to guess the password of the dashboard.
                options.AddPolicy(HangfireDashboardExtensions.RATE_LIMIT_POLICY, httpContext =>
                    CreateAuthPartition(httpContext, permitLimit: 120, window: TimeSpan.FromMinutes(1)));
            }
            else
            {
                foreach (string policyName in new[]
                         {
                             "AuthLoginPolicy", "AuthRegisterPolicy", "AuthRefreshPolicy", "VerifyCodePolicy", "VerifyMailPolicy", "PasswordCheckPolicy",
                             "PasswordResetMailPolicy", "PasswordResetPolicy",
                             "SensitiveWritePolicy", "NewsPreviewPolicy", HangfireDashboardExtensions.RATE_LIMIT_POLICY,
                         })
                {
                    options.AddPolicy(policyName, _ => RateLimitPartition.GetNoLimiter("testing-" + policyName));
                }
            }
        });
    }

    /// <summary>
    /// Configures <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> handling so the real client IP is used for rate limiting
    /// (and HTTPS is detected) behind a reverse proxy. Forwarded headers are only accepted from trusted proxies:
    /// loopback by default, plus <c>ForwardedHeaders:KnownProxies</c> (IP addresses) and <c>ForwardedHeaders:KnownNetworks</c> (CIDR).
    /// Without trusted proxies a client cannot spoof its IP via the header.
    /// </summary>
    private static void AddHermesForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        string[] knownProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        string[] knownNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;

            foreach (string proxy in knownProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
                options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));

            foreach (string network in knownNetworks.Where(n => !string.IsNullOrWhiteSpace(n)))
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network.Trim()));
        });
    }

    private static void EnsureProductionAllowedOrigins(string[] origins, IHostEnvironment environment)
    {
        if (!environment.IsProduction())
            return;

        foreach (string origin in origins)
        {
            if (string.IsNullOrWhiteSpace(origin))
                throw new InvalidOperationException("Cors:AllowedOrigins cannot contain blank entries.");

            string trimmed = origin.Trim();
            if (trimmed is "*" || trimmed.Contains('*', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Cors:AllowedOrigins must list explicit HTTPS (or localhost HTTP) origins in Production; wildcards are not permitted.");
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            {
                throw new InvalidOperationException(
                    $"Cors:AllowedOrigins value '{trimmed}' is not a valid absolute URI.");
            }

            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"Cors:AllowedOrigins in Production expects https origins (http is only permitted for localhost). Got: '{trimmed}'.");
            }
        }
    }

    /// <summary>
    /// Creates a fixed-window partition keyed by the client IP only. Client-controlled values (headers, body) must never be
    /// part of the key, otherwise rotating them yields a fresh bucket per request. Behind a reverse proxy the IP comes from
    /// <c>X-Forwarded-For</c>, which <see cref="AddHermesForwardedHeaders"/> only honours for trusted proxies.
    /// </summary>
    internal static RateLimitPartition<string> CreateAuthPartition(HttpContext httpContext, int permitLimit, TimeSpan window)
    {
        string partitionKey = "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-ip");

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: partitionKey,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            });
    }

    /// <summary>
    /// Constructs a MySQL-backed Hangfire JobStorage instance for scheduling background tasks.
    /// </summary>
    /// <param name="configuration">The application configuration instance.</param>
    /// <returns>A configured <see cref="JobStorage"/> instance.</returns>
    private static JobStorage CreateHangfireJobStorage(IConfiguration configuration)
    {
        string connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["CONNECTION_STRING"]
            ?? throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection or CONNECTION_STRING.");
        string? hangfireConnectionRaw = configuration.GetConnectionString("Hangfire");
        string? hangfireConnection = string.IsNullOrWhiteSpace(hangfireConnectionRaw)
            ? connectionString
            : hangfireConnectionRaw;
        // Most pages of the dashboard use variables in SQL, e.g. @rownum. Without this, they fail with an error.
        hangfireConnection = new MySqlConnectionStringBuilder(hangfireConnection) { AllowUserVariables = true }.ConnectionString;
        return new MySqlStorage(hangfireConnection, new MySqlStorageOptions
        {
            TablesPrefix = "Hangfire"
        });
    }

    /// <summary>
    /// Configures Serilog structured logging for the host builder using configuration settings and correlation span enrichers.
    /// </summary>
    /// <param name="hostBuilder">The host builder instance.</param>
    public static void UseHermesSerilog(this IHostBuilder hostBuilder)
    {
        hostBuilder.UseSerilog((context, _, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .Enrich.FromLogContext()
                .Enrich.WithSpan()
                .Enrich.WithProperty("Application", "Hermes.Api");

            // Outputs in the settings replace this one, e.g. to write JSON with all properties.
            if (!context.Configuration.GetSection("Serilog:WriteTo").Exists())
                configuration.WriteTo.Console(outputTemplate: ConsoleLogFormat.TEMPLATE, formatProvider: CultureInfo.InvariantCulture);
        });
    }
}
