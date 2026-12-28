using Confluent.Kafka;

using Industrial.Diagnostics.Worker.Configuration;
using Industrial.Diagnostics.Worker.Features.Diagnostics;
using Industrial.Diagnostics.Worker.Features.Diagnostics.Advice;
using Industrial.Diagnostics.Worker.Features.Diagnostics.ML;
using Industrial.Diagnostics.Worker.Infrastructure;
using Industrial.Diagnostics.Worker.Infrastructure.Data;
using Industrial.Shared;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

#region config
builder
    .Services.AddOptions<OTelOptions>()
    .Bind(builder.Configuration.GetSection(OTelOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<KafkaOptions>()
    .Bind(builder.Configuration.GetSection(KafkaOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<ConsumerOptions>()
    .Bind(builder.Configuration.GetSection(ConsumerOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<OutboxOptions>()
    .Bind(builder.Configuration.GetSection(OutboxOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<DiagnosisOptions>()
    .Bind(builder.Configuration.GetSection(DiagnosisOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Bound directly because service registration runs before the service provider exists.
var otel = builder.Configuration.GetSection(OTelOptions.Section).Get<OTelOptions>()!;
var kafka = builder.Configuration.GetSection(KafkaOptions.Section).Get<KafkaOptions>()!;
var diagnosis =
    builder.Configuration.GetSection(DiagnosisOptions.Section).Get<DiagnosisOptions>()
    ?? new DiagnosisOptions();
var pgConnectionString = builder.Configuration.GetConnectionString("IndustrialDb");
ArgumentException.ThrowIfNullOrWhiteSpace(pgConnectionString);
#endregion

builder.Services.AddPooledDbContextFactory<AppDbContext>(options =>
    options.UseNpgsql(pgConnectionString)
);

builder
    .Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(otel.ServiceName))
    .WithLogging(logging =>
        logging
            .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(otel.ServiceName))
            .AddOtlpExporter(opt => opt.Endpoint = new Uri(otel.Endpoint))
    )
    .WithMetrics(metrics =>
        metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddMeter(WorkerMetrics.MeterName)
            .AddOtlpExporter(opt => opt.Endpoint = new Uri(otel.Endpoint))
    )
    .WithTracing(tracing =>
        tracing
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddEntityFrameworkCoreInstrumentation()
            .AddSource(WorkerTracing.SourceName)
            .AddOtlpExporter(opt => opt.Endpoint = new Uri(otel.Endpoint))
    );

builder.Services.AddSingleton<WorkerMetrics>();
builder.Services.AddSingleton<DiagnosticsConsumerReadiness>();

builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILogger<IProducer<string, string>>>();
    var config = new ProducerConfig
    {
        BootstrapServers = kafka.BootstrapServers,
        SecurityProtocol = kafka.UseTls ? SecurityProtocol.Ssl : SecurityProtocol.Plaintext,
        SslCaLocation = kafka.UseTls ? kafka.SslCaLocation : null,
        SslCertificateLocation = kafka.UseTls ? kafka.SslCertificateLocation : null,
        SslKeyLocation = kafka.UseTls ? kafka.SslKeyLocation : null,
        Acks = Acks.All,
        EnableIdempotence = true,
        MessageTimeoutMs = 20_000,
        AllowAutoCreateTopics = false,
        MetadataMaxAgeMs = 5000,
    };
    return new ProducerBuilder<string, string>(config)
        .SetErrorHandler((_, e) => logger.LogError("Kafka Producer Error: {Reason}", e.Reason))
        .Build();
});
builder.Services.AddSingleton<IDeadLetterTransport, KafkaDeadLetterTransport>();
builder.Services.AddSingleton<IDeadLetterPublisher, DeadLetterPublisher>();
builder.Services.AddSingleton<IAdminClient>(
    new AdminClientBuilder(
        new AdminClientConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            SecurityProtocol = kafka.UseTls ? SecurityProtocol.Ssl : SecurityProtocol.Plaintext,
            SslCaLocation = kafka.UseTls ? kafka.SslCaLocation : null,
            SslCertificateLocation = kafka.UseTls ? kafka.SslCertificateLocation : null,
            SslKeyLocation = kafka.UseTls ? kafka.SslKeyLocation : null,
            AllowAutoCreateTopics = false,
        }
    ).Build()
);
builder
    .Services.AddHealthChecks()
    .AddCheck<DiagnosticsConsumerReadiness>(
        "kafka_assignment",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready"]
    )
    .AddCheck<DiagnosticsKafkaReadinessCheck>(
        "kafka_topics",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready"],
        timeout: TimeSpan.FromSeconds(KafkaOptions.MaximumReadinessTimeoutSeconds + 1)
    )
    .AddCheck<DiagnosticsDatabaseReadinessCheck>(
        "postgres_migrations",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready"]
    );

builder.Services.AddSingleton(
    new ModelEngine(Path.Combine(AppContext.BaseDirectory, "model.zip"))
);
// The offline advisor is always registered: it is the default and the fallback when an LLM call
// fails. The service's address is validated only when LangChain is actually selected.
builder.Services.AddSingleton<RuleBasedDiagnosisAdvisor>();
if (diagnosis.Provider == DiagnosisProvider.LangChain)
{
    builder
        .Services.AddOptions<DiagnosisServiceOptions>()
        .Bind(builder.Configuration.GetSection(DiagnosisServiceOptions.Section))
        .ValidateDataAnnotations()
        .ValidateOnStart();
    builder.Services.AddHttpClient<IDiagnosisAdvisor, LangChainDiagnosisAdvisor>(
        (services, http) =>
        {
            var service = services.GetRequiredService<IOptions<DiagnosisServiceOptions>>().Value;
            http.BaseAddress = new Uri(service.BaseUrl);
        }
    );
}
else
{
    builder.Services.AddSingleton<IDiagnosisAdvisor>(services =>
        services.GetRequiredService<RuleBasedDiagnosisAdvisor>()
    );
}

// A hosted service, so the consume loop follows the app lifecycle without blocking it.
builder.Services.AddHostedService<TelemetryConsumerWorker>();
builder.Services.AddHostedService<AlertOutboxPublisherWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    const int maxRetries = 5;
    var retryCount = 0;

    while (retryCount < maxRetries)
    {
        try
        {
            using var db = await factory.CreateDbContextAsync();
            await db.Database.MigrateAsync();
            app.Logger.LogInformation("DB Migrations Applied");
            break;
        }
        catch (Exception ex)
        {
            retryCount++;
            app.Logger.LogWarning(
                "⏳ DB Migration Retry {Count}/5: {Error}",
                retryCount,
                ex.Message
            );
            if (retryCount == 5)
                throw;
            await Task.Delay(2000);
        }
    }
}

app.MapGet("/health", () => Results.Ok());
app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions
    {
        Predicate = registration => registration.Tags.Contains("ready"),
    }
);

app.Run();
