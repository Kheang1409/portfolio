using KaiAssistant.API.Extensions;
using KaiAssistant.API.HealthChecks;
using KaiAssistant.API.Middleware;
using KaiAssistant.API.Options;
using KaiAssistant.API.Services;
using KaiAssistant.Application.Extensions;
using KaiAssistant.Application.Interfaces;
using KaiAssistant.Application.Options;
using KaiAssistant.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;
using System.Text.Json;
using System.Net;
var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;

    var knownProxies = builder.Configuration["ForwardedHeaders:KnownProxies"];
    if (!string.IsNullOrWhiteSpace(knownProxies))
    {
        foreach (var proxy in knownProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
    }
});

ValidateCriticalConfiguration(builder.Configuration, builder.Environment);
builder.Host.UseSerilog((context, services, loggerConfiguration) =>
{
    loggerConfiguration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext();
});
builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(
        serviceName: "KaiAssistant.API",
        serviceInstanceId: Environment.GetEnvironmentVariable("INSTANCE_ID") ?? Environment.MachineName))
    .WithTracing(tb =>
    {
        tb.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();
        if (builder.Environment.IsDevelopment())
        {
            tb.AddConsoleExporter();
        }
        var otlpEndpoint = builder.Configuration["OpenTelemetry:OtlpEndpoint"];
        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            tb.AddOtlpExporter(opts => opts.Endpoint = new Uri(otlpEndpoint));
        }
    })
    .WithMetrics(mb => mb
        .AddMeter("KaiAssistant.AssistantService")
        .AddMeter("KaiAssistant.Resume")
        .AddMeter("KaiAssistant.AiGovernance")
        .AddMeter("KaiAssistant.ApiEndpoints")
        .AddMeter("KaiAssistant.RateLimiting")
        .AddMeter("KaiAssistant.Redis")
        .AddMeter("KaiAssistant.Rag")
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation());
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAiOrchestration(builder.Configuration);
builder.Services.AddConfiguredCors(builder.Configuration);
builder.Services.AddMemoryCache();
builder.Services.AddOutputCache();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.AddOptions<RateLimitingOptions>()
    .Bind(builder.Configuration.GetSection(RateLimitingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RequestHardeningOptions>()
    .Bind(builder.Configuration.GetSection(RequestHardeningOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<OpsOptions>()
    .Bind(builder.Configuration.GetSection(OpsOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<AiGovernanceOptions>()
    .Bind(builder.Configuration.GetSection(AiGovernanceOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<AiStreamingOptions>()
    .Bind(builder.Configuration.GetSection(AiStreamingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RagOptions>()
    .Bind(builder.Configuration.GetSection(RagOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<EmbeddingOptions>()
    .Bind(builder.Configuration.GetSection(EmbeddingOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(options => options.Provider.Equals("gemini", StringComparison.OrdinalIgnoreCase), "Only the Gemini production embedding provider is supported.")
    .ValidateOnStart();
builder.Services.AddOptions<ConversationOptions>()
    .Bind(builder.Configuration.GetSection(ConversationOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<OpsSecurityOptions>()
    .Bind(builder.Configuration.GetSection(OpsSecurityOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddPayPalOptions(builder.Configuration);
builder.Services.AddTurnstileVerification();
builder.Services.AddOptions<LoadTestHooksOptions>()
    .Bind(builder.Configuration.GetSection(LoadTestHooksOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddOptions<CspOptions>()
    .Bind(builder.Configuration.GetSection(CspOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IClientContextAccessor, HttpClientContextAccessor>();
builder.Services.AddSingleton<IRateLimitTelemetry, RateLimitTelemetry>();
builder.Services.AddSingleton<IOperationalSimulationState, OperationalSimulationState>();
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<MongoDbHealthCheck>("mongodb", tags: ["ready"])
    .AddCheck<AiProviderHealthCheck>("ai-provider", tags: ["ready"]);
builder.Services.AddSingleton<IExceptionHandler, ArgumentExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, UnauthorizedAccessExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, InvalidOperationExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, NotFoundExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, ValidationExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, RequestTimeoutExceptionHandler>();
builder.Services.AddSingleton<IExceptionHandler, UnhandledExceptionHandler>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.WriteIndented = false;
    });
var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}
app.UseSerilogRequestLogging();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<EndpointMetricsMiddleware>();
app.UseMiddleware<RequestProfilingMiddleware>();
app.UseMiddleware<RequestSizeLimitMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors("AllowNetlifyApp");
app.UseResponseCompression();
app.UseOutputCache();
app.UseForwardedHeaders();
app.UseMiddleware<RedisRateLimitingMiddleware>();
app.UseMiddleware<GlobalExceptionMiddleware>();
var httpsUrlConfigured = builder.Configuration.GetSection("Kestrel").Exists() ||
                         (builder.Configuration["ASPNETCORE_URLS"]?.Contains("https://") ?? false);
if (httpsUrlConfigured)
{
    app.UseHttpsRedirection();
}
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready"),
    ResponseWriter = async (httpContext, report) =>
    {
        httpContext.Response.ContentType = "application/json";
        var payload = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = e.Value.Duration.TotalMilliseconds,
                description = e.Value.Description
            })
        };
        await httpContext.Response.WriteAsJsonAsync(payload).ConfigureAwait(false);
    }
});
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live")
});
app.MapControllers();
app.Run();
static void ValidateCriticalConfiguration(IConfiguration configuration, IHostEnvironment environment)
{
    if (!environment.IsProduction())
    {
        return;
    }
    var mongoConn = FirstNonEmpty(
        Environment.GetEnvironmentVariable("MONGODB_CONNECTIONSTRING"),
        configuration["MongoDB:ConnectionString"]);
    var mongoDb = FirstNonEmpty(
        Environment.GetEnvironmentVariable("MONGODB_DATABASE"),
        configuration["MongoDB:DatabaseName"]);
    if (string.IsNullOrWhiteSpace(mongoConn) || string.IsNullOrWhiteSpace(mongoDb))
    {
        throw new InvalidOperationException("MongoDB configuration is required in production.");
    }
    var aiGovernance = configuration.GetSection(AiGovernanceOptions.SectionName).Get<AiGovernanceOptions>() ?? new AiGovernanceOptions();
    if (aiGovernance.Enabled)
    {
        if (aiGovernance.MaxTokensPerRequest <= 0 || aiGovernance.MaxRequestsPerMinutePerIp <= 0)
        {
            throw new InvalidOperationException("AI governance limits must be positive in production.");
        }
    }

    var turnstile = configuration.GetSection(TurnstileOptions.SectionName).Get<TurnstileOptions>() ?? new TurnstileOptions();
    if (!turnstile.EnforceVerification)
    {
        throw new InvalidOperationException("Turnstile EnforceVerification must be true in production for contact form protection.");
    }
    if (string.IsNullOrWhiteSpace(turnstile.SecretKey))
    {
        throw new InvalidOperationException("Turnstile SecretKey is required in production.");
    }
    if (string.IsNullOrWhiteSpace(turnstile.SiteKey))
    {
        throw new InvalidOperationException("Turnstile SiteKey is required in production.");
    }
    if (string.IsNullOrWhiteSpace(turnstile.AllowedHostnames))
    {
        throw new InvalidOperationException("Turnstile AllowedHostnames is required in production; configure the production domain(s).");
    }

    var payPal = configuration.GetSection("PayPal").Get<KaiAssistant.Infrastructure.Payments.PayPalOptions>() ?? new KaiAssistant.Infrastructure.Payments.PayPalOptions();
    if (string.IsNullOrWhiteSpace(payPal.ClientId) || string.IsNullOrWhiteSpace(payPal.ClientSecret))
    {
        throw new InvalidOperationException("PayPal ClientId and ClientSecret are required in production.");
    }

    var emailEnabledEnv = Environment.GetEnvironmentVariable("SMTP_ENABLED");
    var emailEnabledConfig = configuration["EmailSettings:Enabled"];
    var emailEnabled = !string.IsNullOrWhiteSpace(emailEnabledEnv) && bool.TryParse(emailEnabledEnv, out var e1) ? e1
        : !string.IsNullOrWhiteSpace(emailEnabledConfig) && bool.TryParse(emailEnabledConfig, out var e2) ? e2
        : false;
    if (emailEnabled)
    {
        if (string.IsNullOrWhiteSpace(configuration["EmailSettings:SmtpServer"]))
            throw new InvalidOperationException("Email is enabled but SmtpServer is not configured in production.");
        if (string.IsNullOrWhiteSpace(configuration["EmailSettings:SenderEmail"]))
            throw new InvalidOperationException("Email is enabled but SenderEmail is not configured in production.");
        if (string.IsNullOrWhiteSpace(configuration["EmailSettings:ReceiverEmail"]))
            throw new InvalidOperationException("Email is enabled but ReceiverEmail is not configured in production.");
        if (string.IsNullOrWhiteSpace(configuration["EmailSettings:SenderPassword"]))
            throw new InvalidOperationException("Email is enabled but SenderPassword is not configured in production.");
    }

    var allowedHosts = configuration["AllowedHosts"] ?? "*";
    if (string.Equals(allowedHosts, "*", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("AllowedHosts is set to '*' in production; restrict it to the application's domain(s).");
    }
    static string? FirstNonEmpty(params string?[] candidates)
    {
        return candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }
}
