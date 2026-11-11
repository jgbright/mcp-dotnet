using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace AzureDevOpsMcp.Tests;

/// <summary>
/// The escape hatch's pure half: it must not send this server's token anywhere but this
/// organization, must not hand back a value Azure DevOps marked secret, and must refuse a
/// writing method unless writing is on.
/// </summary>
public class ApiRequestTests
{
    private const string Org = "https://dev.azure.com/contoso";

    [Theory]
    [InlineData("_apis/projects", "core")]
    [InlineData("Project/_apis/release/definitions/31", "vsrm")]
    [InlineData("/Project/_apis/release/releases/4300", "vsrm")]
    [InlineData("Project/_apis/search/codesearchresults", "search")]
    [InlineData("_apis/identities", "vssps")]
    [InlineData("Project/_apis/packaging/feeds/Feed/packages", "feeds")]
    public void The_host_is_inferred_from_the_path_when_it_is_not_given(string path, string host)
    {
        // A /_apis/release/ path on the core host answers 404, which reads as "no such
        // definition". Wrong answer, not an error.
        Assert.Equal(host, ApiRequest.ResolveHost(path, host: null));
    }

    [Fact]
    public void An_explicit_host_wins_and_an_unknown_one_is_refused()
    {
        Assert.Equal("core", ApiRequest.ResolveHost("Project/_apis/release/definitions/31", "core"));

        var e = Assert.Throws<McpException>(() => ApiRequest.ResolveHost("_apis/projects", "elsewhere"));
        Assert.Contains("vsrm", e.Message);
    }

    [Fact]
    public void A_relative_path_is_hung_off_the_resolved_host_with_an_api_version()
    {
        Assert.Equal(
            "https://vsrm.dev.azure.com/contoso/Project/_apis/release/definitions/31?api-version=7.1",
            ApiRequest.Url(Org, "Project/_apis/release/definitions/31", query: null, host: null));

        Assert.Equal(
            "https://dev.azure.com/contoso/_apis/projects?$top=10&api-version=7.1",
            ApiRequest.Url(Org, "_apis/projects", "$top=10", host: null));
    }

    [Fact]
    public void An_api_version_the_caller_chose_is_left_alone()
    {
        // Several endpoints reject a bare 7.1 (work item comments, search, identities), so a
        // caller who named a version means it.
        Assert.Equal(
            "https://vssps.dev.azure.com/contoso/_apis/identities?api-version=7.1-preview.1",
            ApiRequest.Url(Org, "_apis/identities", "api-version=7.1-preview.1", host: null));
    }

    [Fact]
    public void An_absolute_url_inside_the_organization_is_allowed()
    {
        var url = ApiRequest.Url(
            Org, "https://vsrm.dev.azure.com/contoso/Project/_apis/release/releases/1?api-version=7.1",
            query: null, host: null);

        Assert.StartsWith("https://vsrm.dev.azure.com/contoso/", url);
    }

    [Fact]
    public void The_feeds_host_hangs_off_the_organization()
    {
        Assert.Equal("https://feeds.dev.azure.com/contoso", Deployments.FeedsBaseUrl(Org));
        Assert.Equal("https://contoso.feeds.visualstudio.com",
            Deployments.FeedsBaseUrl("https://contoso.visualstudio.com"));
        Assert.StartsWith("https://feeds.dev.azure.com/contoso/Project/_apis/packaging/feeds",
            ApiRequest.Url(Org, "https://feeds.dev.azure.com/contoso/Project/_apis/packaging/feeds",
                query: null, host: null));
    }

    [Theory]
    [InlineData("https://evil.example.com/_apis/projects")]
    [InlineData("https://dev.azure.com/other-org/_apis/projects")]
    [InlineData("https://feeds.dev.azure.com/other-org/_apis/packaging/feeds")]
    public void An_absolute_url_outside_the_organization_is_refused(string url)
    {
        // The request carries this server's bearer token. Following a caller's url anywhere else
        // would hand that token to whoever asked for it.
        var e = Assert.Throws<McpException>(() => ApiRequest.Url(Org, url, query: null, host: null));

        Assert.Contains("not part of this server's organization", e.Message);
    }

    [Fact]
    public void An_empty_path_says_what_one_looks_like()
    {
        Assert.Contains("_apis/release/definitions/31",
            Assert.Throws<McpException>(() => ApiRequest.Url(Org, "  ", null, null)).Message);
    }

    [Fact]
    public void Reading_methods_need_no_gate_and_writing_ones_do()
    {
        Assert.Equal(HttpMethod.Get, ApiRequest.Method(null));
        Assert.Equal(HttpMethod.Get, ApiRequest.Method("get"));
        Assert.Equal(HttpMethod.Head, ApiRequest.Method("HEAD"));

        var e = Assert.Throws<McpException>(() => ApiRequest.Method("POST"));
        Assert.Contains("ADO_MCP_ALLOW_WRITE=true", e.Message);

        using var write = new EnvVar("ADO_MCP_ALLOW_WRITE", "true");
        Assert.Equal(HttpMethod.Post, ApiRequest.Method("post"));
    }

    [Fact]
    public void An_unknown_method_is_refused_before_the_gate_is_consulted()
    {
        Assert.Contains("Use GET", Assert.Throws<McpException>(() => ApiRequest.Method("FETCH")).Message);
    }

    private static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void A_value_the_service_marked_secret_never_survives_the_mask()
    {
        var masked = ApiRequest.Mask(Parse("""
            {
              "variables": { "Payments.ApiKey": { "value": "live_key_51abc", "isSecret": true } },
              "environments": [
                { "name": "Production",
                  "variables": {
                    "Payments.WebhookSecret": { "value": "hook_9zz", "isSecret": true },
                    "OTEL_SERVICE_NAME": { "value": "Payments Webhook" } } }
              ]
            }
            """))!;

        var json = masked.ToJsonString();
        Assert.DoesNotContain("live_key_51abc", json);
        Assert.DoesNotContain("hook_9zz", json);
        // The name and the flag survive: "there is one and you may not have it" is the answer.
        Assert.Contains("Payments.WebhookSecret", json);
        Assert.Contains("\"isSecret\":true", json);
        Assert.Equal("Payments Webhook",
            masked["environments"]![0]!["variables"]!["OTEL_SERVICE_NAME"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void The_mask_follows_the_flag_rather_than_the_endpoint()
    {
        // The walk is over the parsed body, so a shape this server has never seen is masked on
        // the same rule.
        var masked = ApiRequest.Mask(Parse(
            """{"some":{"thing":[{"nested":{"value":"hunter2","isSecret":true,"other":1}}]}}"""))!;

        Assert.DoesNotContain("hunter2", masked.ToJsonString());
        Assert.Equal(1, masked["some"]!["thing"]![0]!["nested"]!["other"]!.GetValue<int>());
    }

    [Fact]
    public void A_flag_that_is_not_true_leaves_the_value_alone()
    {
        var masked = ApiRequest.Mask(Parse("""{"v":{"value":"public","isSecret":false}}"""))!;

        Assert.Equal("public", masked["v"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void The_filter_walks_names_and_maps_over_arrays()
    {
        var body = Parse("""
            {"count":2,"value":[{"name":"Dev","id":1},{"name":"Prod","id":2}]}
            """);

        Assert.Equal("2", ApiRequest.Filter(body, "count")!.ToJsonString());
        Assert.Equal("""["Dev","Prod"]""", ApiRequest.Filter(body, "value[].name")!.ToJsonString());
        Assert.Equal("""{"name":"Prod","id":2}""", ApiRequest.Filter(body, "value[1]")!.ToJsonString());
        Assert.Equal("\"Prod\"", ApiRequest.Filter(body, ".value[1].name")!.ToJsonString());
    }

    [Fact]
    public void Mapping_over_nested_arrays_flattens_to_one_list()
    {
        var body = Parse("""
            {"environments":[
               {"deployPhases":[{"workflowTasks":[{"name":"File Transform"},{"name":"Copy"}]}]},
               {"deployPhases":[{"workflowTasks":[{"name":"Start"}]}]}]}
            """);

        Assert.Equal(
            """["File Transform","Copy","Start"]""",
            ApiRequest.Filter(body, "environments[].deployPhases[].workflowTasks[].name")!.ToJsonString());
    }

    [Fact]
    public void A_filter_that_matches_nothing_is_null_rather_than_an_error()
    {
        // "No such field" is an answer the caller can act on without a second call.
        var body = Parse("""{"value":[{"name":"Dev"}]}""");

        Assert.Null(ApiRequest.Filter(body, "nope"));
        Assert.Null(ApiRequest.Filter(body, "value[9]"));
        Assert.Null(ApiRequest.Filter(body, "count[]"));
    }

    [Fact]
    public void A_mapped_step_that_picks_nothing_is_null_not_an_empty_array()
    {
        // Matching nothing is null. An empty array says "the field exists and holds nothing", a
        // different fact, and the caller decides whether to re-issue on that difference.
        var body = Parse("""{"value":[{"name":"Dev"},{"name":"Prod"}]}""");

        Assert.Null(ApiRequest.Filter(body, "value[].missing"));
    }

    [Theory]
    [InlineData("value[].{id: id, name: name}", ':')]
    [InlineData("environments[].{name: name}", ':')]
    [InlineData("value[] | [0]", '|')]
    [InlineData("value[?name=='Dev']", '?')]
    [InlineData("value[].*", '*')]
    [InlineData("value[].[id, name]", ',')]
    [InlineData("length(value)", '(')]
    [InlineData("value[].\"name\"", '"')]
    public void An_expression_this_projection_cannot_evaluate_is_refused_not_evaluated_to_nothing(
        string filter, char offender)
    {
        // The JMESPath multi-select is the one that arrives. Split on its dots it yields fragments
        // matching no property, so an empty result reads exactly like an empty response.
        var body = Parse("""{"value":[{"name":"Dev","id":1}]}""");

        var error = Assert.Throws<McpException>(() => ApiRequest.Filter(body, filter));

        Assert.Contains($"'{offender}'", error.Message, StringComparison.Ordinal);
        Assert.Contains("value[].name", error.Message, StringComparison.Ordinal);
        Assert.Contains(filter, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_syntax_check_stands_on_its_own_so_it_can_run_before_the_request()
    {
        // The projection is evaluated against the response, so a check that lives only inside
        // Filter refuses the expression after the call has already been paid for. The tool calls
        // this directly, ahead of sending anything.
        var error = Assert.Throws<McpException>(
            () => ApiRequest.Validate("value[].{id: id, name: name}"));

        Assert.Contains("':'", error.Message, StringComparison.Ordinal);
        ApiRequest.Validate("value[].name");
        ApiRequest.Validate("value[].{id,definition.name}");
    }

    [Fact]
    public void A_brace_list_keeps_rows_aligned_when_an_element_lacks_a_field()
    {
        // One call per field drops the running build from the `result` list, so position N in one
        // list is not position N in another. A row per element keeps them together.
        var body = Parse("""
            {"value":[
              {"id":1,"result":"succeeded","definition":{"name":"Web"}},
              {"id":2,"definition":{"name":"Admin"}}
            ]}
            """);

        Assert.Equal(
            """[{"id":1,"result":"succeeded","definition.name":"Web"},{"id":2,"definition.name":"Admin"}]""",
            ApiRequest.Filter(body, "value[].{id,result,definition.name}")!.ToJsonString());
    }

    [Fact]
    public void A_brace_list_on_an_object_gives_one_object()
    {
        var body = Parse("""{"triggers":[1],"environments":[{"name":"QA"},{"name":"Prod"}],"id":7}""");

        Assert.Equal(
            """{"triggers":[1],"environments[].name":["QA","Prod"]}""",
            ApiRequest.Filter(body, "{triggers,environments[].name}")!.ToJsonString());
        Assert.Null(ApiRequest.Filter(body, "{missing,also}"));
    }

    [Fact]
    public void A_secret_stays_masked_inside_a_brace_row()
    {
        var body = ApiRequest.Mask(Parse("""{"variables":{"Key":{"value":"hunter2","isSecret":true}}}"""));

        var row = ApiRequest.Filter(body, "{variables.Key}")!.ToJsonString();

        Assert.DoesNotContain("hunter2", row, StringComparison.Ordinal);
        Assert.Contains(ApiRequest.Redacted, row, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("value[].{id,{name}}")]
    [InlineData("value[].{id}.name")]
    [InlineData("value[].{id,}")]
    [InlineData("value[].{}")]
    public void A_brace_list_anywhere_but_last_or_nested_is_refused(string filter)
    {
        var error = Assert.Throws<McpException>(() => ApiRequest.Validate(filter));

        Assert.Contains("brace list", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_supported_expression_is_not_caught_by_the_syntax_check()
    {
        var body = Parse("""{"count":1,"value":[{"name":"Dev","id":1}]}""");

        Assert.Equal("""["Dev"]""", ApiRequest.Filter(body, "value[].name")!.ToJsonString());
        Assert.Equal("1", ApiRequest.Filter(body, "count")!.ToJsonString());
        Assert.Equal("\"Dev\"", ApiRequest.Filter(body, "value[0].name")!.ToJsonString());
    }

    [Fact]
    public void The_api_version_parameter_fills_in_only_where_the_path_did_not()
    {
        const string org = "https://dev.azure.com/contoso";

        Assert.EndsWith("api-version=7.1",
            ApiRequest.Url(org, "_apis/projects", null, null, null), StringComparison.Ordinal);
        Assert.EndsWith("api-version=7.1-preview.4",
            ApiRequest.Url(org, "_apis/wit/workItems/1/comments", null, null, "7.1-preview.4"),
            StringComparison.Ordinal);

        // A version written into the path or the query is the more specific intent and wins.
        // Callers reach for that spelling long before they find the parameter.
        Assert.EndsWith("api-version=6.0",
            ApiRequest.Url(org, "_apis/projects?api-version=6.0", null, null, "7.1"),
            StringComparison.Ordinal);
        Assert.EndsWith("api-version=5.0",
            ApiRequest.Url(org, "_apis/projects", "api-version=5.0", null, "7.1"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_preview_only_resource_is_recognised_and_retried_once()
    {
        const string message =
            "The requested version \"7.1\" of the resource is under preview. The -preview flag " +
            "must be supplied in the api-version for such requests.";

        Assert.True(ApiRequest.NeedsPreview(400, message));
        Assert.False(ApiRequest.NeedsPreview(404, message));
        Assert.False(ApiRequest.NeedsPreview(400, "The work item does not exist."));

        Assert.Equal(
            "https://x/_apis/discussion/threads?api-version=7.1-preview",
            ApiRequest.WithPreview("https://x/_apis/discussion/threads?api-version=7.1"));
        Assert.Equal(
            "https://x/_apis/threads?api-version=7.1-preview&$top=5",
            ApiRequest.WithPreview("https://x/_apis/threads?api-version=7.1&$top=5"));

        // Null is what stops the retry repeating: a version already carrying -preview failed for
        // some other reason, and sending it again would only spend another request to learn that.
        Assert.Null(ApiRequest.WithPreview("https://x/_apis/threads?api-version=7.1-preview.1"));
        Assert.Null(ApiRequest.WithPreview("https://x/_apis/threads"));
    }

    [Fact]
    public void An_org_scoped_route_reached_under_a_project_says_to_drop_the_prefix()
    {
        // Azure DevOps answers this with "no such controller", which reads as "no such resource"
        // and sends the caller looking at the resource instead of at the prefix.
        const string message = "The controller for path '/Project/_apis/discussion/threads' was not found.";

        Assert.Equal(
            "This route may be organization-scoped rather than project-scoped: try it without the 'Project/' prefix.",
            ApiRequest.ScopeHint(404, message, "Project/_apis/discussion/threads"));

        // Already org-scoped, so the prefix is not the fault and guessing would mislead.
        Assert.Null(ApiRequest.ScopeHint(404, message, "_apis/discussion/threads"));
        Assert.Null(ApiRequest.ScopeHint(404, "The work item does not exist.", "Project/_apis/wit/workitems/1"));
        Assert.Null(ApiRequest.ScopeHint(400, message, "Project/_apis/discussion/threads"));
        // An absolute url's first segment is its scheme, and "drop the 'https:/' prefix" is not
        // the advice.
        Assert.Null(ApiRequest.ScopeHint(
            404, message, "https://vsrm.dev.azure.com/contoso/Project/_apis/release/releases"));
    }

    [Fact]
    public void An_org_scoped_read_is_retried_on_the_url_without_its_project_segment()
    {
        var url = ApiRequest.Url(Org, "Project/_apis/tfvc/changesets/100/changes", "$top=5", host: null);

        Assert.Equal(
            "https://dev.azure.com/contoso/_apis/tfvc/changesets/100/changes?$top=5&api-version=7.1",
            ApiRequest.WithoutProject(url, "Project/_apis/tfvc/changesets/100/changes"));
        Assert.Equal(
            "https://dev.azure.com/contoso/_apis/tfvc/changesets?api-version=7.1",
            ApiRequest.WithoutProject(
                "https://dev.azure.com/contoso/Project/_apis/tfvc/changesets?api-version=7.1",
                "/Project/_apis/tfvc/changesets"));

        // Null is what stops the retry repeating: an unprefixed path has nothing left to drop.
        Assert.Null(ApiRequest.WithoutProject(
            "https://dev.azure.com/contoso/_apis/tfvc/changesets?api-version=7.1", "_apis/tfvc/changesets"));
        Assert.Null(ApiRequest.WithoutProject(
            "https://dev.azure.com/contoso/Project/_apis/x?api-version=7.1",
            "https://dev.azure.com/contoso/Project/_apis/x"));
    }

    [Theory]
    [InlineData("Project/_apis/distributedtask/deploymentgroups")]
    [InlineData("Project/_apis/distributedtask/deploymentgroups/43")]
    [InlineData("/Project/_apis/distributedtask/DeploymentGroups/43/targets")]
    public void A_deployment_group_path_names_the_typed_tools_that_already_answer_it(string path)
    {
        // Two tools cover this endpoint and neither was called once in three weeks while it was
        // walked by hand. Their descriptions were never the problem: nothing sent a caller to them.
        var note = ApiRequest.Pointer(path, null);

        Assert.NotNull(note);
        Assert.Contains("list_deployment_groups", note, StringComparison.Ordinal);
        Assert.Contains("get_release_definition_targets", note, StringComparison.Ordinal);
        Assert.Contains("not a queue id", note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_definition_read_is_pointed_only_when_it_is_chasing_deploy_targets()
    {
        const string path = "Project/_apis/release/definitions/4";

        // Reading the definition is a legitimate raw call and gets no pointer.
        Assert.Null(ApiRequest.Pointer(path, "environments[].name"));
        Assert.Null(ApiRequest.Pointer(path, null));

        // Chasing phases and tags by hand is the corner that has a tool.
        Assert.Contains(
            "get_release_definition_targets",
            ApiRequest.Pointer(path, "environments[].deployPhases[].deploymentInput.tags")!,
            StringComparison.Ordinal);
    }

    [Fact]
    public void An_ordinary_path_gets_no_pointer()
    {
        Assert.Null(ApiRequest.Pointer("Project/_apis/wit/workitems/7938", null));
        Assert.Null(ApiRequest.Pointer("_apis/distributedtask/pools", "value[].name"));
        Assert.Null(ApiRequest.Pointer("Project/_apis/build/builds/7/timeline", null));
        Assert.Null(ApiRequest.Pointer("Project/_apis/git/repositories/app/pullrequests/53/threads", null));
    }

    [Theory]
    [InlineData("Project/_apis/build/builds/7/stages/Deploy_QA", "run_stage")]
    [InlineData("Project/_apis/pipelines/147/preview", "preview_pipeline")]
    [InlineData("Project/_apis/policy/evaluations", "get_pull_request_policies")]
    [InlineData("Project/_apis/git/repositories/app/pullrequests", "create_pull_request")]
    public void A_raw_call_a_typed_tool_now_covers_names_the_tool(string path, string tool)
    {
        // Each of these was reached for by hand in a real session, which is why the tools exist.
        Assert.Contains(tool, ApiRequest.Pointer(path, null)!);
    }

    [Fact]
    public void The_response_shape_names_what_the_projection_was_looking_at()
    {
        // Reported only when a filter matched nothing, which is the case where an empty answer
        // is ambiguous. It is what separates "your expression missed" from "the resource is empty".
        Assert.Equal(
            "an object with keys: count, value",
            ApiRequest.Describe(Parse("""{"count":0,"value":[]}""")));
        Assert.Equal("an empty array", ApiRequest.Describe(Parse("[]")));
        Assert.Equal("an array of 3", ApiRequest.Describe(Parse("[1,2,3]")));
        Assert.Equal("an empty object", ApiRequest.Describe(Parse("{}")));
    }

    [Fact]
    public void A_patch_document_is_sent_as_json_patch_because_nothing_else_reaches_a_work_item()
    {
        // Under application/json every work item PATCH gets a 400 on the content type, so
        // without the inference the escape hatch cannot reach the endpoint at all.
        Assert.Equal(
            ApiRequest.JsonPatchMediaType,
            ApiRequest.ContentType(
                """[{"op":"add","path":"/fields/System.State","value":"Active"}]""", null));
    }

    [Theory]
    [InlineData("""{"query":"SELECT [System.Id] FROM WorkItems"}""")]  // an object, not a patch
    [InlineData("""["Dev","QA"]""")]                                   // an array of the wrong thing
    [InlineData("[]")]                                                 // an empty one says nothing
    [InlineData("""[{"path":"/fields/System.State"}]""")]              // objects, but no op
    [InlineData("[{oops")]                                             // unparseable
    [InlineData(null)]
    public void Anything_that_is_not_a_patch_document_goes_as_plain_json(string? body)
    {
        Assert.Equal(ApiRequest.JsonMediaType, ApiRequest.ContentType(body, null));
    }

    [Fact]
    public void An_explicit_content_type_wins_and_an_unusable_one_is_refused()
    {
        // Same rule as `host`: a wrong inference must not be a dead end.
        Assert.Equal(
            "application/octet-stream",
            ApiRequest.ContentType("""[{"op":"add","path":"/x","value":1}]""", "application/octet-stream"));
        Assert.Equal(
            "application/json; charset=utf-8",
            ApiRequest.ContentType(null, " application/json; charset=utf-8 "));

        var e = Assert.Throws<McpException>(() => ApiRequest.ContentType(null, "not a media type"));
        Assert.Contains("content_type", e.Message);
    }
}

/// <summary>
/// What ado_api_request hands back, checked against the outputSchema it advertises. A result that
/// leaves out a field the schema requires is rejected by a validating client, and the call reads
/// as a failure even though the request did what it was asked.
/// </summary>
public class ApiResponseShapeTests
{
    private const string Url = "https://dev.azure.com/contoso/Project/_apis/build/builds/7/stages/Deploy_QA?api-version=7.1";

    private static readonly System.Text.Json.JsonSerializerOptions Options =
        new(ModelContextProtocol.McpJsonUtilities.DefaultOptions)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

    /// <summary>The required properties of the relaxed schema that the serialized result lacks.</summary>
    private static List<string> MissingRequired(ApiResponseDto result)
    {
        var listing = new ModelContextProtocol.Protocol.ListToolsResult
        {
            Tools =
            [
                new ModelContextProtocol.Protocol.Tool
                {
                    Name = "ado_api_request",
                    OutputSchema = Microsoft.Extensions.AI.AIJsonUtilities.CreateJsonSchema(
                        typeof(ApiResponseDto), serializerOptions: Options,
                        inferenceOptions: Microsoft.Extensions.AI.AIJsonSchemaCreateOptions.Default),
                },
            ],
        };
        var schema = OutputSchemas.Relax(listing).Tools[0].OutputSchema!.Value;
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(result, Options);
        return schema.TryGetProperty("required", out var required)
            ? [.. required.EnumerateArray().Select(r => r.GetString()!).Where(r => !payload.TryGetProperty(r, out _))]
            : [];
    }

    [Theory]
    [InlineData(204, "")]
    [InlineData(200, "")]
    [InlineData(200, "   ")]
    public void An_empty_success_reply_is_a_success_with_its_status_and_no_json(int status, string body)
    {
        // A PATCH that starts a pipeline stage answers this way, and the stage starts.
        var result = ApiRequest.Shape(new RawResponse(status, null, body), Url, filter: null, maxChars: 20000, pointer: null);

        Assert.Equal(status, result.Status);
        Assert.Null(result.Json);
        Assert.Null(result.Text);
        Assert.Null(result.Truncated);
        Assert.Empty(MissingRequired(result));
    }

    [Fact]
    public void A_reply_larger_than_max_chars_comes_back_as_truncated_text_in_the_documented_shape()
    {
        var body = "{\"finalYaml\":\"" + new string('x', 5000) + "\"}";

        var result = ApiRequest.Shape(new RawResponse(200, "application/json", body), Url, filter: null, maxChars: 500, pointer: null);

        Assert.Null(result.Json);
        Assert.True(result.Truncated);
        Assert.Equal(500, result.Text!.Length);
        Assert.Empty(MissingRequired(result));
    }

    [Fact]
    public void A_reply_that_fits_carries_json_and_nothing_else()
    {
        var result = ApiRequest.Shape(
            new RawResponse(200, "application/json", """{"count":1,"value":[{"id":4}]}"""), Url,
            filter: "value[].id", maxChars: 20000, pointer: null);

        Assert.Equal("[4]", result.Json!.Value.GetRawText());
        Assert.Null(result.Text);
        Assert.Empty(MissingRequired(result));
    }
}
