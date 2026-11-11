using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace AzureDevOpsMcp.Tests;

/// <summary>
/// Starting a stage of a YAML run: which stage a name means, what the request asks for, and
/// whether the timeline shows it moved.
/// </summary>
public class RunStageTests : IDisposable
{
    private readonly ILoggerFactory _factory = TestLog.Factory(new FakeSink());

    public void Dispose() => _factory.Dispose();

    private ILogger Log => _factory.CreateLogger("test");

    private static WireTimelineRecord Stage(string identifier, string name, int order, string state = "pending",
        string? result = null, int attempt = 1) =>
        new(Guid.NewGuid().ToString(), null, "Stage", name, state, result, null, null, null, null, null, null, order,
            identifier, attempt);

    private static readonly List<WireTimelineRecord> Timeline =
    [
        Stage("Build", "Build", 1, "completed", "succeeded"),
        Stage("Deploy_QA", "Deploy to QA", 2),
        Stage("Deploy_Prod", "Deploy to Production", 3),
        // A job that shares a stage's name is not a stage.
        new("j1", null, "Job", "Deploy_QA", "pending", null, null, null, null, null, null, null, 1, "Deploy_QA.job"),
    ];

    [Theory]
    [InlineData("Deploy_QA")]
    [InlineData("deploy_qa")]
    [InlineData("Deploy to QA")]
    [InlineData("deploy to qa")]
    public void A_stage_is_named_by_its_identifier_or_its_display_name(string input)
    {
        var (identifier, record) = Stages.Resolve(Timeline, input, Log);

        Assert.Equal("Deploy_QA", identifier);
        Assert.Equal("Deploy to QA", record!.Name);
    }

    [Fact]
    public void A_fragment_resolves_when_it_names_one_stage()
    {
        Assert.Equal("Deploy_Prod", Stages.Resolve(Timeline, "Production", Log).Identifier);
    }

    [Fact]
    public void An_ambiguous_fragment_lists_the_candidates()
    {
        var e = Assert.Throws<McpException>(() => Stages.Resolve(Timeline, "Deploy", Log));

        Assert.Contains("Deploy_QA (Deploy to QA)", e.Message);
        Assert.Contains("Deploy_Prod (Deploy to Production)", e.Message);
    }

    [Fact]
    public void An_unknown_stage_lists_the_ones_the_run_has()
    {
        var e = Assert.Throws<McpException>(() => Stages.Resolve(Timeline, "Staging", Log));

        Assert.Contains("Build", e.Message);
        Assert.Contains("Deploy_QA", e.Message);
    }

    [Fact]
    public void A_run_whose_timeline_lists_no_stages_passes_the_name_through()
    {
        var (identifier, record) = Stages.Resolve([], " Deploy_QA ", Log);

        Assert.Equal("Deploy_QA", identifier);
        Assert.Null(record);
    }

    [Fact]
    public void Run_starts_a_waiting_stage_and_retry_reruns_every_job()
    {
        Assert.Equal("""{"state":"run"}""", Stages.Body(retry: false));
        Assert.Equal("""{"state":"retry","forceRetryAllJobs":true}""", Stages.Body(retry: true));
    }

    [Fact]
    public void A_pending_stage_still_pending_has_not_moved()
    {
        var before = Stage("Deploy_QA", "Deploy to QA", 2);

        Assert.False(Stages.Moved(before, before with { }));
        Assert.True(Stages.Moved(before, before with { State = "inProgress" }));
    }

    [Fact]
    public void A_retried_stage_has_moved_once_its_attempt_changes_even_before_its_state_does()
    {
        var before = Stage("Deploy_QA", "Deploy to QA", 2, "completed", "failed");

        Assert.True(Stages.Moved(before, before with { Attempt = 2 }));
        Assert.False(Stages.Moved(before, null));
    }

    [Fact]
    public void A_state_reads_as_one_word_and_its_result()
    {
        Assert.Equal("completed (failed)", Stages.Describe(Stage("A", "A", 1, "completed", "failed")));
        Assert.Equal("pending", Stages.Describe(Stage("A", "A", 1)));
        Assert.Equal("unknown", Stages.Describe(null));
    }

    [Fact]
    public async Task Running_a_stage_refuses_without_the_write_gate()
    {
        var tools = new AdoTools(new AdoContext(_factory.CreateLogger<AdoContext>()), _factory.CreateLogger<AdoTools>());

        var e = await Assert.ThrowsAsync<McpException>(() => tools.RunStage(7, ""));

        // Refused on the gate, not on the empty stage name, which would be checked next.
        Assert.Contains("ADO_MCP_ALLOW_WRITE=true", e.Message);
    }
}

/// <summary>
/// Compiling a pipeline without running it: what the preview request carries, and the stage summary
/// read off the compiled YAML.
/// </summary>
public class PipelinePreviewTests
{
    [Fact]
    public void A_branch_is_compiled_through_the_self_repositorys_ref()
    {
        var body = Stages.PreviewBody("feature/qa", yamlOverride: null, templateParameters: null);

        Assert.Equal(
            """{"previewRun":true,"resources":{"repositories":{"self":{"refName":"refs/heads/feature/qa"}}}}""",
            body.ToJsonString());
    }

    [Fact]
    public void Without_a_branch_only_the_preview_flag_is_sent()
    {
        Assert.Equal("""{"previewRun":true}""", Stages.PreviewBody(null, null, null).ToJsonString());
    }

    [Fact]
    public void An_override_and_template_parameters_are_carried_as_given()
    {
        var body = Stages.PreviewBody(null, "stages: []\n", Stages.TemplateParameters("""{"env":"qa","count":2}"""));

        Assert.Equal("stages: []\n", (string?)body["yamlOverride"]);
        Assert.Equal("""{"env":"qa","count":2}""", body["templateParameters"]!.ToJsonString());
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("\"qa\"")]
    public void Template_parameters_must_be_an_object(string json)
    {
        var e = Assert.Throws<McpException>(() => Stages.TemplateParameters(json));

        Assert.Contains("JSON object", e.Message);
    }

    [Fact]
    public void Template_parameters_that_are_not_json_say_why()
    {
        var e = Assert.Throws<McpException>(() => Stages.TemplateParameters("{env: qa"));

        Assert.Contains("not valid JSON", e.Message);
    }

    [Fact]
    public void Yaml_with_a_line_break_is_the_override_itself()
    {
        Assert.Equal("stages:\n- stage: A\n", Stages.YamlOverride("stages:\n- stage: A\n"));
        Assert.Null(Stages.YamlOverride("  "));
    }

    [Fact]
    public void A_path_to_a_local_file_is_read()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pipeline-{Guid.NewGuid():N}.yml");
        File.WriteAllText(path, "stages:\n- stage: A\n");
        try
        {
            Assert.Equal("stages:\n- stage: A\n", Stages.YamlOverride(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_yaml_path_that_names_no_file_is_refused_rather_than_compiled()
    {
        var e = Assert.Throws<McpException>(() => Stages.YamlOverride("no-such-pipeline.yml"));

        Assert.Contains(Path.GetFullPath("no-such-pipeline.yml"), e.Message);
    }

    /// <summary>Compiled YAML as the preview returns it: templates expanded, every stage spelled out.</summary>
    private const string Compiled = """
        trigger:
          branches:
            include:
            - main
        stages:
        - stage: Build
          jobs:
          - job: Compile
            steps:
            - script: dotnet build
        - stage: Deploy_QA
          displayName: Deploy to QA
          trigger: manual
          dependsOn: []
          jobs:
          - deployment: QA
            environment: qa
        - stage: Deploy_Staging
          displayName: Deploy_Staging
          jobs: []
        - stage: Deploy_Prod
          dependsOn:
          - Deploy_QA
          - Deploy_Staging
          condition: |
            and(succeeded(), eq(variables['Build.SourceBranch'], 'refs/heads/main'))
          jobs: []
        - stage: Notify
          dependsOn: Deploy_Prod
          condition: always()
          jobs: []
        """;

    [Fact]
    public void Each_stage_is_summarized_by_name_trigger_dependencies_and_condition()
    {
        var stages = Stages.Summarize(Compiled)!;

        Assert.Collection(stages,
            s => Assert.Equal(new PreviewStageDto("Build", null, null, null, null, null), s),
            s =>
            {
                // dependsOn: [] is no dependency, which is what a manual stage needs.
                Assert.Equal("Deploy_QA", s.Stage);
                Assert.Equal("Deploy to QA", s.DisplayName);
                Assert.Equal("manual", s.Trigger);
                Assert.Null(s.DependsOn);
                Assert.Null(s.DependsOnImplicit);
            },
            s =>
            {
                // No dependsOn at all is the stage before it, which a reader most often misses.
                Assert.Null(s.DisplayName); // repeats the name
                Assert.Equal(["Deploy_QA"], s.DependsOn!);
                Assert.True(s.DependsOnImplicit);
            },
            s =>
            {
                Assert.Equal(["Deploy_QA", "Deploy_Staging"], s.DependsOn!);
                Assert.Null(s.DependsOnImplicit);
                Assert.Equal("and(succeeded(), eq(variables['Build.SourceBranch'], 'refs/heads/main'))", s.Condition);
            },
            s =>
            {
                Assert.Equal(["Deploy_Prod"], s.DependsOn!);
                Assert.Equal("always()", s.Condition);
            });
    }

    [Fact]
    public void A_pipeline_without_stages_has_no_stage_summary()
    {
        Assert.Null(Stages.Summarize("jobs:\n- job: Build\n  steps:\n  - script: echo hi\n"));
        Assert.Null(Stages.Summarize(""));
    }

    [Fact]
    public void Yaml_that_cannot_be_read_throws_for_the_tool_to_fall_back_on()
    {
        Assert.Throws<YamlDotNet.Core.SemanticErrorException>(() => Stages.Summarize("stages: [\n- a: b: c"));
    }
}
