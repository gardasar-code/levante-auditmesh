using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Webhooks;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Integrations;

/// <summary>Every change is told once, only to whom it concerns, and without a word about a defect.</summary>
public sealed class NotificationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Key = "whsec_c3ludGhldGljLXNpZ25pbmcta2V5";

    private readonly TemporaryDirectory _secrets = new();
    private readonly ConcurrentQueue<Message> _received = [];
    private WebApplication _receiver = null!;
    private AuditPipeline _pipeline = null!;
    private int _status = StatusCodes.Status204NoContent;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Address => _receiver.Urls.First();

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_secrets.Combine("chat"), Key, Ct);
        _receiver = WebApplication.CreateSlimBuilder().Build();
        _receiver.Urls.Add("http://127.0.0.1:0");
        _receiver.MapPost("/{**path}", async (HttpRequest request, HttpResponse response) =>
        {
            using var reader = new StreamReader(request.Body);
            _received.Enqueue(new Message(
                request.Path, await reader.ReadToEndAsync(Ct), request.Headers[SignedMessage.IdHeader].ToString(), request.Headers[SignedMessage.TimeHeader].ToString(),
                request.Headers[SignedMessage.SignatureHeader].ToString()));
            response.Headers.RetryAfter = "120";
            response.Headers.Location = "http://127.0.0.1:1/";
            response.StatusCode = _status;
            await response.WriteAsync(_status == 204 ? string.Empty : "canary-answer", Ct);
        });
        await _receiver.StartAsync(Ct);
        _pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, settings => settings with { Notifications = [Target()] },
            services => services.AddScoped<CommandExecutor>().AddIntegrations(
                new IntegrationOptions { PrivateHosts = [new Uri(Address).Authority], SecretsDirectory = _secrets.Path }, new PortalAddress("https://audit.example")));
        await _pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        // From now on.
        Assert.Equal(0, await CollectAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await _pipeline.DisposeAsync();
        await _receiver.DisposeAsync();
        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Tell_The_Numbers_And_Nothing_Else_When_An_Audit_Is_Finished()
    {
        var run = await _pipeline.RunAsync(Ct);

        Assert.Equal((1, 0), (await CollectAsync(), await CollectAsync()));
        Assert.Equal(DeliveryStatus.Sent, (await SendAsync())!.Status);
        Assert.Null(await SendAsync());

        var message = Assert.Single(_received);
        Assert.True(SignedMessage.IsSigned(Key, message.Id, message.Timestamp, message.Signature, Encoding.UTF8.GetBytes(message.Body)));
        var body = JsonSerializer.Deserialize<JsonElement>(message.Body);
        Assert.Equal(("audit.finished", run.Id.ToString()), (body.GetProperty("type").GetString(), body.GetProperty("data").GetProperty("runId").GetString()));
        Assert.EndsWith($" https://audit.example/w/shop/runs/{run.Id}", body.GetProperty("text").GetString(), StringComparison.Ordinal);
        var findings = await _pipeline.QueryAsync(static database => database.Findings, Ct);
        Assert.Equal(findings.Count, body.GetProperty("data").GetProperty("findings").GetProperty("new").GetInt32());
        Assert.All(findings, item =>
        {
            Assert.DoesNotContain(item.Title, message.Body, StringComparison.Ordinal);
            Assert.DoesNotContain(item.Rule, message.Body, StringComparison.Ordinal);
        });
        foreach (var part in (string[])[".cs", ".ts", "canary", run.RequestedBy])
        {
            Assert.DoesNotContain(part, message.Body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(500, DeliveryStatus.Pending, "The server failed with 500.")]
    [InlineData(429, DeliveryStatus.Pending, "The server asks to wait.")]
    [InlineData(302, DeliveryStatus.Blocked, "The server answered with a redirect.")]
    [InlineData(404, DeliveryStatus.Blocked, "The server refused the request (404). Check the address, the credential and its rights.")]
    [InlineData(400, DeliveryStatus.Blocked, "The server does not accept the content (400).")]
    public async Task Should_Repeat_Only_What_Can_Help_When_The_Receiver_Does_Not_Take_It(int status, DeliveryStatus expected, string reason)
    {
        await _pipeline.RunAsync(Ct);
        await CollectAsync();
        _status = status;

        var first = (await SendAsync())!;

        Assert.Equal((expected, reason, 1), (first.Status, first.Reason, first.Attempts));
        // Nobody asks again before the pause is over.
        Assert.Null(await SendAsync());
        _status = 204;
        _pipeline.Time.Advance(TimeSpan.FromMinutes(3));
        var second = await SendAsync();
        Assert.Equal(expected == DeliveryStatus.Pending ? DeliveryStatus.Sent : null, second?.Status);
        Assert.Single(_received.Select(static item => (item.Id, item.Body)).Distinct());
        Assert.Equal(expected == DeliveryStatus.Blocked ? 1 : 0, (await StuckAsync()));
    }

    [Fact]
    public async Task Should_Give_Up_And_Say_So_When_The_Receiver_Never_Answers()
    {
        await _pipeline.RunAsync(Ct);
        await CollectAsync();
        _status = 500;
        Notification? last = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            last = await SendAsync() ?? last;
            _pipeline.Time.Advance(TimeSpan.FromHours(1));
        }

        Assert.Equal((DeliveryStatus.Failed, 6, 6), (last!.Status, last.Attempts, _received.Count));
        Assert.Equal(1, await StuckAsync());

        // A later message that arrives ends the alert.
        _status = 204;
        await _pipeline.RunAsync(Ct);
        await CollectAsync();
        await SendAsync();
        Assert.Equal(0, await StuckAsync());
    }

    [Fact]
    public async Task Should_Say_That_A_Person_Is_Needed_When_Something_Waits()
    {
        var finished = await _pipeline.RunAsync(Ct);
        await _pipeline.DoAsync<AuditMeshDbContext, int>((database, token) => database.Runs.Where(row => row.Id == finished.Id).ExecuteUpdateAsync(
            static update => update.SetProperty(static row => row.Status, RunStatus.Blocked).SetProperty(static row => row.FinishedAt, (DateTimeOffset?)null).SetProperty(static row => row.StatusReason, "canary-reason"), token), Ct);
        var now = _pipeline.Time.GetUtcNow();
        await _pipeline.DoAsync<IApprovalStore, bool>(
            async (store, token) =>
            {
                await store.AddAsync(
                    new ApprovalRequest
                    {
                        Id = Guid.CreateVersion7(),
                        Workspace = TestData.Shop,
                        Requester = "canary-client",
                        Command = StartRun.Name,
                        IdempotencyKey = "one",
                        ContentHash = "none",
                        Subject = "shop",
                        Content = "{}",
                        Right = AccessRight.ManageRuns,
                        Status = ApprovalStatus.Waiting,
                        RequestedAt = now,
                        ExpiresAt = now.AddHours(1),
                    },
                    token);
                return true;
            },
            Ct);

        Assert.Equal(2, await CollectAsync());
        while (await SendAsync() is not null)
        {
        }

        Assert.Equal(["approval.waiting", "audit.stuck"], _received.Select(static item => JsonSerializer.Deserialize<JsonElement>(item.Body).GetProperty("type").GetString()).Order());
        Assert.All(_received, static item => Assert.DoesNotContain("canary", item.Body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Should_Tell_Only_What_Concerns_The_Target_When_It_Is_Limited()
    {
        await ApplyAsync(Target() with { Id = "web-only", Repositories = [RepositoryId.Parse("orders-web")] });
        await CollectAsync();
        await _pipeline.RunAsync(Ct);
        Assert.Equal(0, await CollectAsync());

        await _pipeline.RunAsync(Ct, repositories: "orders-web");

        Assert.Equal(1, await CollectAsync());
    }

    [Fact]
    public async Task Should_Not_Tell_The_Past_When_A_Target_Is_Switched_On()
    {
        await ApplyAsync(Target() with { Enabled = false });
        await _pipeline.RunAsync(Ct);
        Assert.Equal(0, await CollectAsync());
        _pipeline.Time.Advance(TimeSpan.FromMinutes(1));
        await ApplyAsync(Target());

        Assert.Equal(0, await CollectAsync());
    }

    [Fact]
    public async Task Should_Not_Send_When_The_Settings_Changed_In_Between()
    {
        await _pipeline.RunAsync(Ct);
        await CollectAsync();
        await ApplyAsync(Target() with { Events = [NotificationEvent.AuditStuck] });

        Assert.Equal(DeliveryStatus.Superseded, (await SendAsync())!.Status);
        Assert.Empty(_received);
    }

    [Theory]
    [InlineData("https://receiver.example/hook", "The server is not in the list of allowed ones (Integrations:AllowedHosts).")]
    [InlineData(null, "The credential 'missing' is not available on the server.")]
    public async Task Should_Call_Nobody_When_The_Installation_Does_Not_Allow_It(string? url, string reason)
    {
        await ApplyAsync(url is null ? Target() with { SecretRef = SecretRef.Parse("secret:missing") } : Target() with { Url = url });
        await _pipeline.RunAsync(Ct);
        await CollectAsync();

        var sent = (await SendAsync())!;

        Assert.Equal((DeliveryStatus.Blocked, reason), (sent.Status, sent.Reason));
        Assert.Empty(_received);
    }

    [Fact]
    public async Task Should_Use_The_Address_And_Never_Show_It_When_It_Is_A_Secret()
    {
        await File.WriteAllTextAsync(_secrets.Combine("address"), $"{Address}/canary-token?x=1", Ct);
        await ApplyAsync(Target() with { Url = null, UrlRef = SecretRef.Parse("secret:address"), SecretRef = null });
        await _pipeline.RunAsync(Ct);
        await CollectAsync();
        _status = 404;

        var sent = (await SendAsync())!;

        Assert.Equal(("/canary-token", string.Empty), Assert.Single(_received) is var message ? (message.Path, message.Signature) : default);
        Assert.DoesNotContain("canary", sent.Reason + sent.Content, StringComparison.Ordinal);
    }

    private sealed record Message(string Path, string Body, string Id, string Timestamp, string Signature);

    private NotificationSettings Target() => new()
    {
        Id = "chat",
        Enabled = true,
        Url = $"{Address}/hook",
        SecretRef = SecretRef.Parse("secret:chat"),
        Events = [.. Enum.GetValues<NotificationEvent>()],
    };

    private Task<int> CollectAsync() => _pipeline.DoAsync<NotificationSender, int>(static (sender, token) => sender.CollectAsync(token), Ct);

    private Task<Notification?> SendAsync() => _pipeline.DoAsync<NotificationSender, Notification?>(static (sender, token) => sender.SendNextAsync(token), Ct);

    private async Task<int> StuckAsync() => (await _pipeline.DoAsync<ISystemReader, DependencyState>(
        (reader, token) => reader.GetDependenciesAsync(_pipeline.Time.GetUtcNow().AddDays(-1), token), Ct)).StuckDeliveries;

    private Task ApplyAsync(NotificationSettings target) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, token) => await store.ApplyAsync((await store.FindAsync(TestData.Shop, token))! with { Notifications = [target] }, token), Ct);
}
