using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace AzureDevOpsMcp;

/// <summary>
/// The pure half of driving a YAML pipeline's stages and compiling one without running it: which
/// stage a name means, the request bodies, and a summary of the compiled YAML's stages. The tools
/// in <see cref="AdoTools"/> do the requests.
/// </summary>
internal static class Stages
{
    /// <summary>The stages endpoint is preview-only; a bare 7.1 is refused.</summary>
    internal const string StagesApi = "api-version=7.1-preview.1";

    /// <summary>
    /// The stage <paramref name="input"/> names among a run's timeline records. A stage has a
    /// reference name (<c>identifier</c>, which the endpoint takes) and a display name, and either
    /// is accepted: exact first, either kind, then the shared lenient rule over both. A run whose
    /// timeline lists no stages yet gets the input passed through, so the service is the one to
    /// say whether it exists.
    /// </summary>
    internal static (string Identifier, WireTimelineRecord? Record) Resolve(
        IReadOnlyList<WireTimelineRecord> records, string input, ILogger log)
    {
        input = input.Trim();
        var stages = records
            .Where(r => string.Equals(r.Type, "Stage", StringComparison.OrdinalIgnoreCase) && r.Identifier is { Length: > 0 })
            .OrderBy(r => r.Order ?? 0)
            .ToList();
        if (stages.Count == 0)
        {
            return (input, null);
        }
        var exact = stages.FirstOrDefault(s => string.Equals(s.Identifier, input, StringComparison.OrdinalIgnoreCase))
                    ?? stages.FirstOrDefault(s => string.Equals(s.Name, input, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return (exact.Identifier!, exact);
        }
        var candidates = stages
            .Select(s => new AdoTools.Named(s.Identifier!, Label(s)))
            .ToList();
        var resolved = AdoTools.Resolve(input, _ => false, candidates, "stage", log);
        return (resolved.Id, stages.First(s => s.Identifier == resolved.Id));
    }

    /// <summary>A stage as the candidates list it: its reference name, and its display name when that differs.</summary>
    internal static string Label(WireTimelineRecord stage) =>
        stage.Name is { Length: > 0 } name && !string.Equals(name, stage.Identifier, StringComparison.Ordinal)
            ? $"{stage.Identifier} ({name})"
            : stage.Identifier!;

    /// <summary>
    /// The PATCH body: <c>run</c> starts a stage that is waiting to be started, which is what a
    /// manually triggered stage is; <c>retry</c> reruns one that finished, all of its jobs rather
    /// than only the failed ones.
    /// </summary>
    internal static string Body(bool retry) => retry
        ? """{"state":"retry","forceRetryAllJobs":true}"""
        : """{"state":"run"}""";

    /// <summary>A stage's state as one word, its result after it when it has one.</summary>
    internal static string Describe(WireTimelineRecord? stage) => stage is null
        ? "unknown"
        : (stage.State ?? "unknown") + (stage.Result is { Length: > 0 } result ? $" ({result})" : "");

    /// <summary>
    /// Whether the stage has moved since the request: a new attempt, a new state, or a new result.
    /// A pending stage that is still pending has not started, whatever the PATCH answered.
    /// </summary>
    internal static bool Moved(WireTimelineRecord? before, WireTimelineRecord? after) =>
        after is not null && (before is null ||
            after.Attempt != before.Attempt ||
            !string.Equals(after.State, before.State, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(after.Result, before.Result, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The YAML to compile in place of the pipeline's own file: <paramref name="value"/> itself, or
    /// the file it names. A value with a line break is YAML; a single line is a file when one
    /// exists there, and a single line ending in .yml or .yaml that names no file is refused, since
    /// compiling the path as YAML would only fail obscurely.
    /// </summary>
    internal static string? YamlOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (value.Contains('\n'))
        {
            return value;
        }
        var trimmed = value.Trim();
        var path = Path.GetFullPath(trimmed);
        if (File.Exists(path))
        {
            return File.ReadAllText(path);
        }
        if (trimmed.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
        {
            throw new McpException(
                $"`yaml_override` names no file: {path}. A relative path is resolved against this " +
                $"server's working directory, {Environment.CurrentDirectory}.");
        }
        return value;
    }

    /// <summary>`template_parameters` as the JSON object the preview takes, or null.</summary>
    internal static JsonObject? TemplateParameters(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonNode.Parse(json) as JsonObject
                ?? throw new McpException(
                    "`template_parameters` must be a JSON object of parameter name to value, e.g. " +
                    "{\"environment\": \"qa\"}.");
        }
        catch (JsonException e)
        {
            throw new McpException($"`template_parameters` is not valid JSON: {e.Message}");
        }
    }

    /// <summary>
    /// The preview request: a run that compiles and does not start. The branch decides which
    /// version of the pipeline's YAML is compiled, through the self repository's ref.
    /// </summary>
    internal static JsonObject PreviewBody(string? branch, string? yamlOverride, JsonObject? templateParameters)
    {
        var body = new JsonObject { ["previewRun"] = true };
        if (branch is { Length: > 0 })
        {
            body["resources"] = new JsonObject
            {
                ["repositories"] = new JsonObject
                {
                    ["self"] = new JsonObject { ["refName"] = AdoTools.FullBranch(branch) },
                },
            };
        }
        if (yamlOverride is not null)
        {
            body["yamlOverride"] = yamlOverride;
        }
        if (templateParameters is not null)
        {
            body["templateParameters"] = templateParameters;
        }
        return body;
    }

    /// <summary>
    /// Each stage of the compiled YAML: its name, `trigger`, `dependsOn` and `condition`. A stage
    /// that leaves `dependsOn` out depends on the stage before it, and that dependency is filled in
    /// and marked implicit, because it is the one a reader most often gets wrong — a manually
    /// triggered stage cannot have one. `dependsOn: []` is no dependency. Null when the YAML has
    /// no top-level `stages`, which is a single-stage pipeline. Throws <see cref="YamlException"/>
    /// on YAML it cannot read.
    /// </summary>
    internal static List<PreviewStageDto>? Summarize(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count == 0 ||
            stream.Documents[0].RootNode is not YamlMappingNode root ||
            Child(root, "stages") is not YamlSequenceNode stages)
        {
            return null;
        }

        var result = new List<PreviewStageDto>();
        string? previous = null;
        foreach (var node in stages.Children.OfType<YamlMappingNode>())
        {
            var name = Scalar(Child(node, "stage"));
            if (name is null)
            {
                // A template reference left unexpanded, which a compiled preview should not have.
                continue;
            }
            var displayName = Scalar(Child(node, "displayName"));
            List<string>? dependsOn;
            bool? implicitDependency = null;
            switch (Child(node, "dependsOn"))
            {
                case null:
                    dependsOn = previous is null ? null : [previous];
                    implicitDependency = previous is null ? null : true;
                    break;
                case YamlSequenceNode list:
                    var names = list.Children.Select(Scalar).OfType<string>().ToList();
                    dependsOn = names.Count > 0 ? names : null;
                    break;
                case var single:
                    dependsOn = Scalar(single) is { Length: > 0 } one ? [one] : null;
                    break;
            }
            result.Add(new PreviewStageDto(
                name,
                string.Equals(displayName, name, StringComparison.Ordinal) ? null : displayName,
                Scalar(Child(node, "trigger")),
                dependsOn,
                implicitDependency,
                Scalar(Child(node, "condition"))?.Trim()));
            previous = name;
        }
        return result;
    }

    private static YamlNode? Child(YamlMappingNode node, string key) =>
        node.Children.FirstOrDefault(p => p.Key is YamlScalarNode { Value: { } k } && k == key).Value;

    private static string? Scalar(YamlNode? node) =>
        node is YamlScalarNode { Value: { Length: > 0 } value } ? value : null;
}
