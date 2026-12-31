using System.Text;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Webhooks;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit.Webhooks;

public sealed class WebhookMessageTests
{
    private const string Sha = "1111111111111111111111111111111111111111";
    private const string Zeros = "0000000000000000000000000000000000000000";

    [Fact]
    public void Should_Read_A_Push_When_It_Comes_From_Either_Server()
    {
        var expected = new WebhookMessage(WebhookEvent.Push, "acme/shop", "main", CommitSha.Parse(Sha));

        Assert.Equal(expected, Parse(WebhookKind.GitHub, "push", $$$$"""{"ref":"refs/heads/main","after":"{{{{Sha}}}}","repository":{"full_name":"acme/shop"}}"""));
        Assert.Equal(expected, Parse(WebhookKind.GitLab, "Push Hook", $$$$"""{"ref":"refs/heads/main","after":"{{{{Sha}}}}","project":{"path_with_namespace":"acme/shop"}}"""));
        Assert.Null(Parse(WebhookKind.GitHub, "push", $$$$"""{"ref":"refs/heads/main","after":"{{{{Zeros}}}}","repository":{"full_name":"acme/shop"}}""")!.Commit);
        Assert.Null(Parse(WebhookKind.GitHub, "push", $$$$"""{"ref":"refs/tags/v1","after":"{{{{Sha}}}}","repository":{"full_name":"acme/shop"}}"""));
    }

    [Theory]
    [InlineData("opened", "acme/shop", false, true, false)]
    [InlineData("synchronize", "Acme/Shop", true, true, false)]
    [InlineData("ready_for_review", "stranger/shop", false, true, true)]
    [InlineData("edited", "acme/shop", false, false, false)]
    [InlineData("closed", "acme/shop", false, false, false)]
    public void Should_Take_Only_New_Commits_When_A_Pull_Request_Changes(string action, string source, bool draft, bool relevant, bool fork)
    {
        var message = Parse(WebhookKind.GitHub, "pull_request", $$$$"""
            {"action":"{{{{action}}}}","number":7,"pull_request":{"title":"ignored","draft":{{{{(draft ? "true" : "false")}}}},"head":{"sha":"{{{{Sha}}}}","repo":{"full_name":"{{{{source}}}}"}},"base":{"ref":"main","repo":{"full_name":"acme/shop"}}} }
            """);

        Assert.Equal(relevant ? new WebhookMessage(WebhookEvent.Proposal, "acme/shop", "main", CommitSha.Parse(Sha), 7, fork, draft) : null, message);
    }

    [Theory]
    [InlineData("\"action\":\"open\"", "{}", true)]
    [InlineData("\"action\":\"update\",\"oldrev\":\"x\"", "{}", true)]
    [InlineData("\"action\":\"update\"", "{\"title\":{}}", false)]
    [InlineData("\"action\":\"update\"", "{\"draft\":{\"previous\":true,\"current\":false}}", true)]
    [InlineData("\"action\":\"update\"", "{\"draft\":{\"previous\":false,\"current\":true}}", false)]
    [InlineData("\"action\":\"merge\"", "{}", false)]
    [InlineData("\"state\":\"opened\"", "{}", false)]
    public void Should_Take_Only_New_Commits_When_A_Merge_Request_Changes(string action, string changes, bool relevant)
    {
        var message = Parse(WebhookKind.GitLab, "Merge Request Hook", $$$$"""
            {"project":{"path_with_namespace":"acme/shop"},"changes":{{{{changes}}}},"object_attributes":{{{{{action}}}},"iid":7,"target_branch":"main","draft":false,"source_project_id":1,"target_project_id":1,"last_commit":{"id":"{{{{Sha}}}}"}}}
            """);

        Assert.Equal(relevant ? new WebhookMessage(WebhookEvent.Proposal, "acme/shop", "main", CommitSha.Parse(Sha), 7) : null, message);
    }

    [Theory]
    [InlineData("push", "[]")]
    [InlineData("push", "not json")]
    [InlineData("push", """{"ref":"refs/heads/main","after":"--upload-pack=x","repository":{"full_name":"acme/shop"}}""")]
    [InlineData("push", """{"ref":7,"after":"x","repository":{}}""")]
    [InlineData("pull_request", """{"action":"opened","number":0}""")]
    public void Should_Refuse_The_Content_When_It_Is_Not_An_Event(string name, string body) =>
        Assert.False(WebhookMessage.TryParse(WebhookKind.GitHub, name, Encoding.UTF8.GetBytes(body), out _));

    [Fact]
    public void Should_Ignore_An_Event_When_Its_Name_Is_Not_Known() => Assert.Null(Parse(WebhookKind.GitHub, "ping", """{"zen":"x"}"""));

    private static WebhookMessage? Parse(WebhookKind kind, string name, string body)
    {
        Assert.True(WebhookMessage.TryParse(kind, name, Encoding.UTF8.GetBytes(body), out var message));
        return message;
    }
}
