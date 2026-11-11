using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace AzureDevOpsMcp;

/// <summary>
/// The pure half of opening a pull request and reading its policies: the request bodies, the
/// owned-paths check, and the verdict over the blocking policies. The tools in
/// <see cref="AdoTools"/> do the requests.
/// </summary>
internal static class PullRequests
{
    /// <summary>
    /// Azure DevOps refuses a pull request description longer than this. Checked before anything is
    /// sent, so the caller learns the limit rather than reading a 400.
    /// </summary>
    internal const int DescriptionLimit = 4000;

    /// <summary>The service's own spellings, which are also what `merge_strategy` takes.</summary>
    internal static readonly string[] MergeStrategies = ["squash", "rebase", "rebaseMerge", "noFastForward"];

    /// <summary>The merge strategy as the service spells it, matched case-insensitively.</summary>
    internal static string? MergeStrategy(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }
        return MergeStrategies.FirstOrDefault(s => string.Equals(s, input.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException(
                $"`merge_strategy` '{input}' is not one Azure DevOps has. Pass one of: " +
                string.Join(", ", MergeStrategies) + ".");
    }

    /// <summary>
    /// The description from the argument or from the file named, never both. A file is read as
    /// UTF-8, which is how a long Markdown description arrives without being JSON-escaped by hand.
    /// </summary>
    internal static string? Description(string? description, string? descriptionFile)
    {
        if (description is not null && descriptionFile is { Length: > 0 })
        {
            throw new McpException("Pass `description` or `description_file`, not both.");
        }
        if (descriptionFile is { Length: > 0 })
        {
            var path = Path.GetFullPath(descriptionFile);
            if (!File.Exists(path))
            {
                throw new McpException(
                    $"`description_file` names no file: {path}. A relative path is resolved against " +
                    $"this server's working directory, {Environment.CurrentDirectory}.");
            }
            description = File.ReadAllText(path);
        }
        if (description is { Length: > DescriptionLimit })
        {
            throw new McpException(
                $"The description is {description.Length} characters; Azure DevOps refuses a pull " +
                $"request description over {DescriptionLimit}. Shorten it, or move the detail into " +
                "a comment with add_pull_request_comment once the pull request exists.");
        }
        return string.IsNullOrWhiteSpace(description) ? null : description;
    }

    /// <summary>
    /// The create request. Absent arguments are absent keys, not nulls, so nothing is sent that the
    /// caller did not ask for. Work item ids go as strings, which is how <c>workItemRefs</c> takes them.
    /// </summary>
    internal static JsonObject CreateBody(
        string sourceRef, string targetRef, string title, string? description, bool draft,
        IReadOnlyList<int> workItems, IReadOnlyList<string> reviewerIds)
    {
        var body = new JsonObject
        {
            ["sourceRefName"] = sourceRef,
            ["targetRefName"] = targetRef,
            ["title"] = title,
        };
        if (description is not null)
        {
            body["description"] = description;
        }
        if (draft)
        {
            body["isDraft"] = true;
        }
        if (workItems.Count > 0)
        {
            body["workItemRefs"] = new JsonArray([.. workItems.Select(id =>
                (JsonNode)new JsonObject { ["id"] = id.ToString(CultureInfo.InvariantCulture) })]);
        }
        if (reviewerIds.Count > 0)
        {
            body["reviewers"] = new JsonArray([.. reviewerIds.Select(id => (JsonNode)new JsonObject { ["id"] = id })]);
        }
        return body;
    }

    /// <summary>
    /// The update that sets auto-complete and the completion options, or null when none was asked
    /// for. Auto-complete cannot be set in the create request: it names the identity that set it,
    /// which is the pull request's creator, known only once it exists. The completion options are
    /// stored whether or not auto-complete is on, and are what the Complete button then defaults to.
    /// </summary>
    internal static JsonObject? CompletionBody(
        string? setById, bool autoComplete, string? mergeStrategy, bool deleteSourceBranch)
    {
        if (!autoComplete && mergeStrategy is null && !deleteSourceBranch)
        {
            return null;
        }
        if (autoComplete && setById is null)
        {
            throw new McpException(
                "Azure DevOps did not report who created the pull request, so auto-complete has " +
                "no identity to be set by. It was created without it.");
        }
        var options = new JsonObject();
        if (mergeStrategy is not null)
        {
            options["mergeStrategy"] = mergeStrategy;
        }
        if (deleteSourceBranch)
        {
            options["deleteSourceBranch"] = true;
        }
        var body = new JsonObject { ["completionOptions"] = options };
        if (autoComplete)
        {
            body["autoCompleteSetBy"] = new JsonObject { ["id"] = setById };
        }
        return body;
    }

    /// <summary>
    /// Which owned-paths file to check against: the argument, else ADO_MCP_OWNED_PATHS_FILE. An
    /// empty argument turns the check off even when the variable is set.
    /// </summary>
    internal static string? OwnedPathsFile(string? argument, string? setting) =>
        argument is null ? setting : argument.Trim() is { Length: > 0 } named ? named : null;

    /// <summary>
    /// The entries of an owned-paths file: one per line, blank lines and <c>#</c> comments
    /// ignored. An entry ending in <c>/</c> covers everything under it; any other names one file.
    /// A missing leading slash is supplied, since every path compared against it has one.
    /// </summary>
    internal static List<string> OwnedEntries(string text) =>
        [.. text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.StartsWith('/') ? l : "/" + l)];

    /// <summary>Whether a repository path falls under an entry. Case is ignored, as TFVC and Windows checkouts do.</summary>
    internal static bool IsOwned(string path, IReadOnlyList<string> owned)
    {
        var p = path.StartsWith('/') ? path : "/" + path;
        return owned.Any(entry => entry.EndsWith('/')
            ? p.StartsWith(entry, StringComparison.OrdinalIgnoreCase)
            : p.Equals(entry, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The changed files outside every entry, in order and without repeats. Both sides of a rename
    /// count: moving a file out of a folder the list does not own changes that folder. Folders are
    /// not files and are left out.
    /// </summary>
    internal static List<string> Outside(IEnumerable<WireGitChange> changes, IReadOnlyList<string> owned)
    {
        var outside = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes)
        {
            if (change.Item is { IsFolder: true } || change.Item?.GitObjectType is "tree")
            {
                continue;
            }
            foreach (var path in new[] { change.Item?.Path, change.SourceServerItem, change.OriginalPath })
            {
                if (path is { Length: > 0 } && seen.Add(path) && !IsOwned(path, owned))
                {
                    outside.Add(path);
                }
            }
        }
        return outside;
    }

    /// <summary>
    /// The artifact id the policy evaluations endpoint is keyed on. It names the project by id,
    /// which is why the tools read it off the pull request rather than asking for it.
    /// </summary>
    internal static string ArtifactId(string projectId, int pullRequestId) =>
        $"vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The enabled policies, each named the way the branch policy page names it: a build policy by
    /// its own display name when it has one, else by the pipeline it runs; a status policy by the
    /// status it waits for; anything else by its type.
    /// </summary>
    internal static List<PolicyDto> Policies(IEnumerable<WirePolicyEvaluation> evaluations) =>
        [.. evaluations
            .Where(e => e.Configuration?.IsEnabled is not false)
            .Select(e => new PolicyDto(
                Name(e.Configuration),
                e.Status,
                e.Configuration?.IsBlocking is true ? true : null,
                Int(e.Context, "buildId"),
                Bool(e.Context, "isExpired") is true ? true : null))];

    private static string? Name(WirePolicyConfiguration? configuration)
    {
        var type = configuration?.Type?.DisplayName;
        var settings = configuration?.Settings;
        if (Str(settings, "displayName") is { } named)
        {
            return named;
        }
        if (Int(settings, "buildDefinitionId") is { } definition)
        {
            return $"{type ?? "Build"} (pipeline {definition})";
        }
        if (Str(settings, "statusName") is { } status)
        {
            return Str(settings, "statusGenre") is { } genre ? $"{type}: {genre}/{status}" : $"{type}: {status}";
        }
        return type;
    }

    /// <summary>
    /// One answer over the blocking policies. A rejected or broken one fails the pull request; all
    /// of them approved or not applicable passes it, including when none is blocking; anything
    /// still queued or running is pending. No evaluations at all is <c>none</c>, kept apart from
    /// <c>passed</c> because a pull request opened seconds ago has none yet either.
    /// </summary>
    internal static string Verdict(IReadOnlyList<PolicyDto> policies)
    {
        if (policies.Count == 0)
        {
            return "none";
        }
        var blocking = policies.Where(p => p.Blocking is true).ToList();
        if (blocking.Any(p => p.Status is "rejected" or "broken"))
        {
            return "failed";
        }
        return blocking.All(p => p.Status is "approved" or "notApplicable") ? "passed" : "pending";
    }

    /// <summary>
    /// How long after creation an empty policy list is taken to mean the branch has no policies,
    /// rather than that the service has not evaluated them yet. Evaluations are created with the
    /// pull request, so this is generous.
    /// </summary>
    internal static readonly TimeSpan PolicyGrace = TimeSpan.FromMinutes(2);

    /// <summary>Whether a policies wait can stop on this verdict.</summary>
    internal static bool Settled(string verdict, DateTimeOffset? created, DateTimeOffset now) => verdict switch
    {
        "passed" or "failed" => true,
        "none" => created is null || now - created.Value >= PolicyGrace,
        _ => false,
    };

    private static string? Str(Dictionary<string, JsonElement>? bag, string key) =>
        bag is not null && bag.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String &&
        v.GetString() is { Length: > 0 } s
            ? s
            : null;

    private static int? Int(Dictionary<string, JsonElement>? bag, string key) =>
        bag is not null && bag.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt32(out var n)
            ? n
            : null;

    private static bool? Bool(Dictionary<string, JsonElement>? bag, string key) =>
        bag is not null && bag.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;
}
