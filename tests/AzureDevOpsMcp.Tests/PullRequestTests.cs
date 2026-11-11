using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace AzureDevOpsMcp.Tests;

/// <summary>
/// Opening a pull request: what the create and completion requests carry, the description from a
/// file, and the owned-paths check that stops a pull request a blocking build check would fail.
/// </summary>
public class PullRequestCreateTests
{
    [Theory]
    [InlineData("squash", "squash")]
    [InlineData("SQUASH", "squash")]
    [InlineData("rebasemerge", "rebaseMerge")]
    [InlineData("noFastForward", "noFastForward")]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    public void A_merge_strategy_is_sent_in_the_services_own_spelling(string? input, string? expected)
    {
        Assert.Equal(expected, PullRequests.MergeStrategy(input));
    }

    [Fact]
    public void An_unknown_merge_strategy_lists_the_ones_there_are()
    {
        var e = Assert.Throws<McpException>(() => PullRequests.MergeStrategy("merge"));

        Assert.Contains("squash, rebase, rebaseMerge, noFastForward", e.Message);
    }

    [Fact]
    public void A_description_file_is_read_whole_so_nothing_needs_escaping()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pr-{Guid.NewGuid():N}.md");
        const string markdown = "## Why\n\n\"Quoted\", `code`, a \\ backslash and a\ttab.\n";
        File.WriteAllText(path, markdown);
        try
        {
            Assert.Equal(markdown, PullRequests.Description(null, path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_missing_description_file_names_where_it_looked()
    {
        var e = Assert.Throws<McpException>(() => PullRequests.Description(null, "no-such-description.md"));

        Assert.Contains(Path.GetFullPath("no-such-description.md"), e.Message);
        Assert.Contains("working directory", e.Message);
    }

    [Fact]
    public void A_description_and_a_description_file_together_are_refused()
    {
        var e = Assert.Throws<McpException>(() => PullRequests.Description("text", "file.md"));

        Assert.Contains("not both", e.Message);
    }

    [Fact]
    public void A_description_past_the_services_limit_is_refused_before_anything_is_sent()
    {
        var e = Assert.Throws<McpException>(() => PullRequests.Description(new string('x', 4001), null));

        Assert.Contains("4001 characters", e.Message);
        Assert.Contains("4000", e.Message);
        Assert.Equal(4000, PullRequests.Description(new string('x', 4000), null)!.Length);
    }

    [Fact]
    public void A_blank_description_is_no_description()
    {
        Assert.Null(PullRequests.Description("  \n", null));
    }

    [Fact]
    public void The_create_request_carries_only_what_was_asked_for()
    {
        var body = PullRequests.CreateBody("refs/heads/feature/x", "refs/heads/main", "Fix it", null, false, [], []);

        Assert.Equal(
            """{"sourceRefName":"refs/heads/feature/x","targetRefName":"refs/heads/main","title":"Fix it"}""",
            body.ToJsonString());
    }

    [Fact]
    public void Work_items_go_as_string_ids_and_reviewers_as_identity_ids()
    {
        var body = PullRequests.CreateBody(
            "refs/heads/feature/x", "refs/heads/main", "Fix it", "Body", draft: true,
            [5201, 5202], ["11111111-2222-3333-4444-555555555555"]);

        Assert.Equal("Body", (string?)body["description"]);
        Assert.True((bool)body["isDraft"]!);
        Assert.Equal("""[{"id":"5201"},{"id":"5202"}]""", body["workItemRefs"]!.ToJsonString());
        Assert.Equal("""[{"id":"11111111-2222-3333-4444-555555555555"}]""", body["reviewers"]!.ToJsonString());
    }

    [Fact]
    public void No_completion_request_is_made_when_nothing_about_completion_was_asked()
    {
        Assert.Null(PullRequests.CompletionBody("creator", autoComplete: false, mergeStrategy: null, deleteSourceBranch: false));
    }

    [Fact]
    public void Auto_complete_is_set_by_the_creator_with_the_completion_options()
    {
        var body = PullRequests.CompletionBody("creator-id", autoComplete: true, "squash", deleteSourceBranch: true)!;

        Assert.Equal(
            """{"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":true},"autoCompleteSetBy":{"id":"creator-id"}}""",
            body.ToJsonString());
    }

    [Fact]
    public void Completion_options_are_stored_without_auto_complete()
    {
        // They are what the Complete button then defaults to, so a merge strategy alone is worth sending.
        var body = PullRequests.CompletionBody("creator-id", autoComplete: false, "rebase", deleteSourceBranch: false)!;

        Assert.Equal("""{"completionOptions":{"mergeStrategy":"rebase"}}""", body.ToJsonString());
    }

    [Theory]
    [InlineData(null, "owned.txt", "owned.txt")]
    [InlineData(null, null, null)]
    [InlineData("paths.txt", "owned.txt", "paths.txt")]
    [InlineData("", "owned.txt", null)]
    [InlineData("  ", "owned.txt", null)]
    public void The_owned_paths_file_comes_from_the_argument_then_the_setting_and_empty_turns_it_off(
        string? argument, string? setting, string? expected)
    {
        Assert.Equal(expected, PullRequests.OwnedPathsFile(argument, setting));
    }

    private static readonly List<string> Owned = PullRequests.OwnedEntries(
        "# Paths this repository owns.\r\n" +
        "/owned.txt\r\n" +
        "\r\n" +
        "/docs/\r\n" +
        "/build/pipeline.yml\r\n" +
        "tools/\r\n");

    [Theory]
    [InlineData("/docs/readme.md", true)]
    [InlineData("/DOCS/Guide/setup.md", true)]
    [InlineData("/build/pipeline.yml", true)]
    [InlineData("/build/other.yml", false)]
    [InlineData("/docs", false)]
    [InlineData("/docsite/index.md", false)]
    [InlineData("/tools/run.ps1", true)]
    [InlineData("owned.txt", true)]
    public void A_line_ending_in_a_slash_covers_a_folder_and_any_other_line_one_file(string path, bool owned)
    {
        Assert.Equal(owned, PullRequests.IsOwned(path, Owned));
    }

    [Fact]
    public void Comments_and_blank_lines_are_not_entries()
    {
        Assert.Equal(["/owned.txt", "/docs/", "/build/pipeline.yml", "/tools/"], Owned);
    }

    [Fact]
    public void Both_sides_of_a_rename_count_and_folders_and_repeats_do_not()
    {
        List<WireGitChange> changes =
        [
            new(new WireGitItem("/docs/moved.md"), "rename", SourceServerItem: "/src/moved.md"),
            new(new WireGitItem("/src", IsFolder: true), "edit"),
            new(new WireGitItem("/lib", GitObjectType: "tree"), "edit"),
            new(new WireGitItem("/docs/readme.md"), "edit"),
            new(new WireGitItem("/src/app.cs"), "edit"),
            new(new WireGitItem("/src/app.cs"), "edit"),
        ];

        Assert.Equal(["/src/moved.md", "/src/app.cs"], PullRequests.Outside(changes, Owned));
    }

    [Fact]
    public async Task Creating_refuses_without_the_write_gate_before_reading_anything()
    {
        using var factory = TestLog.Factory(new FakeSink());
        var tools = new AdoTools(new AdoContext(factory.CreateLogger<AdoContext>()), factory.CreateLogger<AdoTools>());

        // A file that does not exist would fail first if the gate were not consulted first.
        var e = await Assert.ThrowsAsync<McpException>(() =>
            tools.CreatePullRequest("repo", "feature/x", "Fix it", description_file: "no-such-file.md"));

        Assert.Contains("ADO_MCP_ALLOW_WRITE=true", e.Message);
    }
}

/// <summary>
/// A pull request's policies, and the one verdict over the blocking ones that a session waits on.
/// </summary>
public class PullRequestPolicyTests
{
    private static Dictionary<string, JsonElement> Bag(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static WirePolicyEvaluation Evaluation(
        string status, string type, bool blocking = true, string settings = "{}", string context = "{}",
        bool enabled = true) =>
        new($"e-{type}", status, new WirePolicyConfiguration(1, blocking, enabled, new WirePolicyType("t", type), Bag(settings)), Bag(context));

    [Fact]
    public void The_artifact_id_names_the_project_by_id()
    {
        Assert.Equal(
            "vstfs:///CodeReview/CodeReviewId/0f6a3e7c-0000-0000-0000-000000000001/53",
            PullRequests.ArtifactId("0f6a3e7c-0000-0000-0000-000000000001", 53));
    }

    [Fact]
    public void Each_policy_is_named_the_way_the_branch_policy_page_names_it()
    {
        var policies = PullRequests.Policies(
        [
            Evaluation("running", "Build", settings: """{"displayName":"PR build","buildDefinitionId":147}""",
                context: """{"buildId":9001,"isExpired":false}"""),
            Evaluation("queued", "Build", settings: """{"buildDefinitionId":12}""", context: """{"isExpired":true}"""),
            Evaluation("approved", "Status", settings: """{"statusName":"scan","statusGenre":"security"}"""),
            Evaluation("approved", "Minimum number of reviewers", blocking: false),
        ]);

        Assert.Collection(policies,
            p => Assert.Equal(new PolicyDto("PR build", "running", true, 9001, null), p),
            p => Assert.Equal(new PolicyDto("Build (pipeline 12)", "queued", true, null, true), p),
            p => Assert.Equal(new PolicyDto("Status: security/scan", "approved", true, null, null), p),
            p => Assert.Equal(new PolicyDto("Minimum number of reviewers", "approved", null, null, null), p));
    }

    [Fact]
    public void A_disabled_policy_is_not_reported()
    {
        Assert.Empty(PullRequests.Policies([Evaluation("approved", "Build", enabled: false)]));
    }

    private static PolicyDto P(string status, bool blocking = true) => new("p", status, blocking ? true : null, null, null);

    [Fact]
    public void No_evaluations_is_none_not_passed()
    {
        // A pull request opened seconds ago has none yet, and that is not a green light.
        Assert.Equal("none", PullRequests.Verdict([]));
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("broken")]
    public void One_blocking_policy_that_failed_fails_the_pull_request(string status)
    {
        Assert.Equal("failed", PullRequests.Verdict([P("approved"), P(status), P("running")]));
    }

    [Fact]
    public void An_optional_policy_that_failed_does_not()
    {
        Assert.Equal("passed", PullRequests.Verdict([P("approved"), P("rejected", blocking: false)]));
    }

    [Fact]
    public void Not_applicable_counts_as_passed_and_anything_unfinished_as_pending()
    {
        Assert.Equal("passed", PullRequests.Verdict([P("approved"), P("notApplicable")]));
        Assert.Equal("pending", PullRequests.Verdict([P("approved"), P("queued")]));
        Assert.Equal("pending", PullRequests.Verdict([P("running")]));
    }

    [Fact]
    public void A_wait_stops_on_a_verdict_and_on_none_only_once_the_pull_request_has_had_time_to_be_evaluated()
    {
        var now = DateTimeOffset.Parse("2026-11-11T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(PullRequests.Settled("passed", now, now));
        Assert.True(PullRequests.Settled("failed", now, now));
        Assert.False(PullRequests.Settled("pending", now.AddHours(-1), now));
        Assert.False(PullRequests.Settled("none", now.AddSeconds(-30), now));
        Assert.True(PullRequests.Settled("none", now.AddMinutes(-5), now));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("closed", false)]
    [InlineData("Policies", true)]
    public void Until_chooses_what_the_pull_request_wait_waits_for(string? until, bool policies)
    {
        Assert.Equal(policies, AdoTools.WaitsForPolicies(until));
    }

    [Fact]
    public void An_unknown_until_is_refused()
    {
        var e = Assert.Throws<McpException>(() => AdoTools.WaitsForPolicies("merged"));

        Assert.Contains("closed or policies", e.Message);
    }
}
