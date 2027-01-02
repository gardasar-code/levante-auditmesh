using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Settings;

public sealed class SettingsViewTests
{
    private static readonly WorkspaceId Shop = WorkspaceId.Parse("shop");

    private static readonly RepositoryId Orders = RepositoryId.Parse("orders");

    [Fact]
    public void Should_Show_No_Address_And_No_Credential_When_Settings_Are_Read()
    {
        var view = SettingsView.From(Create(), Access(), new RetentionOptions { EvidenceDays = 90, ExchangeDays = 7 });

        var text = JsonSerializer.Serialize(view, AuditMeshJson.Options);
        Assert.DoesNotContain("private", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((90, 7), (view.EvidenceDays, view.ExchangeDays));
        Assert.Equal(["orders", "billing"], view.Repositories.Select(static item => item.Id.Value));
        var orders = view.Repositories[0];
        Assert.Equal(["**/generated/**"], orders.Exclude);
        Assert.Equal(("xunit", true, false), (orders.Tests, orders.Repairs, orders.PublishesRepairs));
        Assert.Equal("messages", Assert.Single(view.Notifications).Id);
        Assert.Equal("pushes", Assert.Single(view.Webhooks).Id);
    }

    [Fact]
    public void Should_Show_Only_Visible_Repositories_When_The_Caller_Is_Limited()
    {
        var view = SettingsView.From(Create(), Access(Orders), new RetentionOptions { EvidenceDays = 90, ExchangeDays = 7 });

        Assert.Equal(Orders, Assert.Single(view.Repositories).Id);
        Assert.Empty(view.Notifications);
        Assert.Empty(view.Webhooks);
        Assert.Empty(view.AlertSources);
    }

    private static AccessContext Access(params RepositoryId[] repositories) => new()
    {
        Actor = "tester",
        Role = Role.Viewer,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = Shop, Repositories = repositories.Length == 0 ? null : repositories.ToHashSet() }],
    };

    private static WorkspaceSettings Create() => new()
    {
        Id = Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories =
        [
            Repository("orders") with { Exclude = ["**/generated/**"], Tests = new TestSettings { Recipe = "private-recipe", Directory = "private", Framework = "xunit" }, Repair = new RepairSettings() },
            Repository("billing"),
        ],
        Groups = [],
        Relationships = [],
        Schedules = [],
        AlertSources = [new AlertSourceSettings { Id = "ci", Repositories = [Orders], Tools = ["Semgrep"] }],
        Notifications = [new NotificationSettings { Id = "messages", Url = "https://private.example", SecretRef = SecretRef.Parse("secret:private"), Events = [NotificationEvent.AuditFinished] }],
        Webhooks = [new WebhookSettings { Id = "pushes", Kind = WebhookKind.GitHub, SecretRef = SecretRef.Parse("secret:private"), Project = "private/orders", Repository = Orders }],
    };

    private static RepositorySettings Repository(string id) => new()
    {
        Id = RepositoryId.Parse(id),
        Source = new SourceSettings { Kind = SourceKind.Local, Path = "/private/" + id },
        Branch = "main",
        Profiles = AuditProfiles.All,
        Exclude = [],
        Tags = [],
    };
}
