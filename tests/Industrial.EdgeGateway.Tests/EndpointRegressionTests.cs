using System.Net;
using System.Net.Http.Json;

using Industrial.Sensor.EdgeGateway.Configuration;
using Industrial.Sensor.EdgeGateway.Features.Buffer;
using Industrial.Sensor.EdgeGateway.Infrastructure;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Industrial.EdgeGateway.Tests;

public sealed class EndpointRegressionTests
{
    [Fact]
    public async Task Full_buffer_acknowledges_retries_but_sheds_new_ids_without_writing_them()
    {
        await using var connection = await OpenConnectionAsync();
        await using var app = await CreateAppAsync(connection, maxDepth: 1);
        using var client = CreateClient(app);
        const string url = "/api/local/telemetry";
        var reading = new TelemetryDto(
            Guid.CreateVersion7().ToString("D"), "EQ-1", 1, DateTimeOffset.UtcNow, 90, 45
        );
        var next = reading with { MessageId = Guid.CreateVersion7().ToString("D"), SequenceNumber = 2 };

        using var first = await client.PostAsJsonAsync(url, reading);
        using var retry = await client.PostAsJsonAsync(url, reading);
        using var overflow = await client.PostAsJsonAsync(url, next);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, overflow.StatusCode);
        Assert.True(overflow.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal(1, app.Services.GetRequiredService<BufferDepth>().Current);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EdgeDbContext>();
        Assert.Equal(reading.MessageId, (await db.TelemetryRecords.SingleAsync()).MessageId);
    }

    [Fact]
    public async Task Delayed_retry_of_quarantined_id_is_acknowledged_without_requeueing()
    {
        await using var connection = await OpenConnectionAsync();
        await using var app = await CreateAppAsync(connection);
        var messageId = Guid.CreateVersion7().ToString("D");

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EdgeDbContext>();
            db.QuarantinedTelemetryRecords.Add(
                new QuarantinedTelemetryRecord
                {
                    MessageId = messageId,
                    OriginalQueueId = 7,
                    EquipmentId = "EQ-quarantined",
                    SequenceNumber = 11,
                    OccurredAt = DateTimeOffset.UtcNow.AddMinutes(-2),
                    BufferedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                    EngineTemperature = 81,
                    OilPressure = 42,
                    RejectedAt = DateTimeOffset.UtcNow,
                    RejectionCode = BufferSettlementStore.CloudRejectionCode,
                    RejectionReason = BufferSettlementStore.CloudRejectionReason,
                }
            );
            await db.SaveChangesAsync();
        }

        using var client = CreateClient(app);
        var response = await client.PostAsJsonAsync(
            "/api/local/telemetry",
            new TelemetryDto(
                messageId,
                "EQ-quarantined",
                11,
                DateTimeOffset.UtcNow,
                81,
                42
            )
        );

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await using var verificationScope = app.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<EdgeDbContext>();
        Assert.Empty(await verificationDb.TelemetryRecords.ToListAsync());
        Assert.Equal(0, app.Services.GetRequiredService<BufferDepth>().Current);
    }

    private static async Task<WebApplication> CreateAppAsync(SqliteConnection connection, int maxDepth = 100)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<EdgeDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddSingleton<BufferDepth>();
        builder.Services.AddSingleton<BufferMutationGate>();
        builder.Services.AddSingleton<EdgeMetrics>();
        builder.AddSensorSecurity(new SensorSecurityOptions { Enabled = false });
        builder.Services.Configure<BufferOptions>(options =>
        {
            options.Path = "unused.db";
            options.MaxDepth = maxDepth;
            options.SettledIdRetentionHours = 24;
            options.QuarantineRetentionHours = 168;
            options.QuarantineMaxRows = 100;
        });

        var app = builder.Build();
        app.MapReceiverEndpoints();

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EdgeDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        await app.StartAsync();
        return app;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var server = app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>();
        return new HttpClient { BaseAddress = new Uri(addresses!.Addresses.Single()) };
    }

    private static async Task<SqliteConnection> OpenConnectionAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        return connection;
    }
}
