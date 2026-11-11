using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace AzureDevOpsMcp;

/// <summary>
/// The escape hatch: one REST call the typed tools do not cover, made with the credential this
/// server already holds. Without it a session that needs a field no tool returns reaches for
/// AZURE_DEVOPS_PAT and `Invoke-RestMethod`, a second and usually stale credential. Everything
/// here is pure: which host a path belongs to, which media type a body is sent under, whether a
/// url is still inside this organization, masking what Azure DevOps marked secret, and projecting
/// a response down to the part that was asked for.
/// </summary>
internal static class ApiRequest
{
    /// <summary>What replaces a value Azure DevOps marked secret. Never the value itself.</summary>
    internal const string Redacted = "[redacted]";

    /// <summary>
    /// The hosts of one organization (see <c>docs/azure-devops-server.md</c>). `host` names
    /// one of these. Nothing else is reachable: the request carries this server's bearer token,
    /// which belongs to this organization alone.
    /// </summary>
    internal static IReadOnlyDictionary<string, Func<string, string>> Hosts { get; } =
        new Dictionary<string, Func<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["core"] = org => org,
            ["vsrm"] = Deployments.VsrmBaseUrl,
            ["search"] = Search.BaseUrl,
            ["vssps"] = Writes.VsspsBaseUrl,
            ["feeds"] = Deployments.FeedsBaseUrl,
        };

    /// <summary>
    /// Which host answers a path. A <c>/_apis/release/</c> path on the core host answers 404
    /// rather than redirecting, which reads as "that definition does not exist". An explicit
    /// `host` always wins.
    /// </summary>
    internal static string ResolveHost(string path, string? host)
    {
        if (host is { Length: > 0 })
        {
            return Hosts.ContainsKey(host)
                ? host
                : throw new McpException(
                    $"Unknown host '{host}'. Use one of: {string.Join(", ", Hosts.Keys)}.");
        }
        var normalized = "/" + path.TrimStart('/');
        return normalized.Contains("/_apis/release/", StringComparison.OrdinalIgnoreCase) ? "vsrm"
            : normalized.Contains("/_apis/search/", StringComparison.OrdinalIgnoreCase) ? "search"
            : normalized.Contains("/_apis/identities", StringComparison.OrdinalIgnoreCase) ? "vssps"
            : normalized.Contains("/_apis/packaging/", StringComparison.OrdinalIgnoreCase) ? "feeds"
            : "core";
    }

    /// <summary>
    /// The absolute url to call. A relative path hangs off the resolved host. An absolute one is
    /// accepted only when it addresses this organization, since the request would otherwise hand
    /// this server's Azure DevOps token to whatever host the caller named.
    /// </summary>
    internal static string Url(string orgUrl, string path, string? query, string? host,
        string? apiVersion = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new McpException("`path` is required, e.g. _apis/release/definitions/31.");
        }

        string url;
        if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(path, UriKind.Absolute, out var absolute))
            {
                throw new McpException($"`path` is not a valid url: {path}");
            }
            var allowed = Hosts.Values.Select(f => new Uri(f(orgUrl))).ToList();
            if (!allowed.Any(a =>
                    string.Equals(a.Host, absolute.Host, StringComparison.OrdinalIgnoreCase) &&
                    absolute.AbsolutePath.StartsWith(a.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            {
                throw new McpException(
                    $"'{absolute.Host}{absolute.AbsolutePath}' is not part of this server's organization " +
                    $"({orgUrl}). This tool only calls the organization it is configured for; pass a " +
                    "path relative to it instead.");
            }
            url = path;
        }
        else
        {
            url = $"{Hosts[ResolveHost(path, host)](orgUrl)}/{path.TrimStart('/')}";
        }

        if (query is { Length: > 0 })
        {
            url += (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + query.TrimStart('?', '&');
        }
        // Azure DevOps refuses a request with no api-version. A version already in the path or
        // the query wins over the parameter, being the more specific statement of intent.
        if (!url.Contains("api-version=", StringComparison.OrdinalIgnoreCase))
        {
            var version = apiVersion is { Length: > 0 } ? apiVersion.Trim() : DefaultApiVersion;
            url += (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "api-version=" + version;
        }
        return url;
    }

    /// <summary>The version every typed tool sends, and the default for the escape hatch.</summary>
    internal const string DefaultApiVersion = "7.1";

    /// <summary>
    /// Whether Azure DevOps refused this call only because the resource is in preview. It says so
    /// in a machine-recognisable way and names the fix, so the retry needs no caller turn.
    /// </summary>
    internal static bool NeedsPreview(int status, string message) =>
        status == 400 &&
        message.Contains("under preview", StringComparison.OrdinalIgnoreCase) &&
        message.Contains("-preview", StringComparison.Ordinal);

    /// <summary>
    /// The same url with <c>-preview</c> on its api-version, or null when it already has one, which
    /// is what stops the retry from repeating.
    /// </summary>
    internal static string? WithPreview(string url)
    {
        var marker = url.IndexOf("api-version=", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return null;
        }
        var start = marker + "api-version=".Length;
        var end = url.IndexOf('&', start);
        var value = end < 0 ? url[start..] : url[start..end];
        if (value.Contains("-preview", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return url[..start] + value + "-preview" + (end < 0 ? "" : url[end..]);
    }

    /// <summary>
    /// Azure DevOps answers an org-scoped route reached under a project with a 404 saying no
    /// controller was found for the path. That reads as "no such resource" and sends the caller
    /// after the resource rather than the prefix; the scope is not visible in the path either way.
    /// </summary>
    internal static string? ScopeHint(int status, string message, string path)
    {
        if (status != 404 ||
            !message.Contains("controller for path", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var trimmed = path.TrimStart('/');
        var slash = trimmed.IndexOf('/');
        // A path that starts with _apis is already org-scoped, so the prefix is not the fault.
        if (slash <= 0 || trimmed.StartsWith("_apis", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var prefix = trimmed[..slash];
        // An absolute url's "prefix" is its scheme, and dropping that is not the advice.
        if (prefix.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }
        return $"This route may be organization-scoped rather than project-scoped: try it without " +
               $"the '{prefix}/' prefix.";
    }

    /// <summary>
    /// The url with the path's first segment, the project, removed: what a read is retried on after
    /// <see cref="ScopeHint"/> says the route is organization-scoped. Null under the same conditions
    /// as the hint (no first segment, a path already starting with _apis, an absolute url), which
    /// is also what stops the retry from repeating.
    /// </summary>
    internal static string? WithoutProject(string url, string path)
    {
        var trimmed = path.TrimStart('/');
        var slash = trimmed.IndexOf('/');
        if (slash <= 0 || trimmed.StartsWith("_apis", StringComparison.OrdinalIgnoreCase) ||
            trimmed[..slash].Contains(':', StringComparison.Ordinal))
        {
            return null;
        }
        var at = url.IndexOf("/" + trimmed, StringComparison.Ordinal);
        return at < 0 ? null : url[..at] + url[(at + 1 + slash)..];
    }

    /// <summary>
    /// The methods this tool will send. GET and HEAD are reads; anything else is a write and goes
    /// through the same gate as every other mutation in this server.
    /// </summary>
    internal static HttpMethod Method(string? method)
    {
        var name = (method ?? "GET").Trim().ToUpperInvariant();
        if (name is not ("GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE"))
        {
            throw new McpException($"Unknown method '{method}'. Use GET, HEAD, POST, PUT, PATCH or DELETE.");
        }
        if (name is not ("GET" or "HEAD"))
        {
            AdoTools.RequireWriteEnabled();
        }
        return new HttpMethod(name);
    }

    /// <summary>
    /// Azure DevOps' two request media types, which are not interchangeable. The work item
    /// endpoints take a JSON Patch document and answer anything sent as <c>application/json</c>
    /// with a 400 naming <c>application/json-patch+json</c> as the only type they accept. The
    /// release endpoints take an ordinary object and reject a patch document. Same split as
    /// <see cref="AdoClient.PatchAsync{T}"/> against <see cref="AdoClient.PatchJsonAsync{T}"/>.
    /// </summary>
    internal const string JsonMediaType = "application/json";

    /// <inheritdoc cref="JsonMediaType"/>
    internal const string JsonPatchMediaType = "application/json-patch+json";

    /// <summary>
    /// Which media type the body goes out under, inferred from the body: RFC 6902 makes a patch
    /// document an array of objects each carrying <c>op</c>, and nothing else Azure DevOps accepts
    /// looks like that. Without the inference this tool cannot reach a work item endpoint at all,
    /// since every PATCH is refused on the content type before the document is read. An explicit
    /// <c>content_type</c> wins, as an explicit <c>host</c> does, so a wrong inference is not a
    /// dead end.
    /// </summary>
    internal static string ContentType(string? body, string? contentType)
    {
        if (contentType is { Length: > 0 })
        {
            var named = contentType.Trim();
            return MediaTypeHeaderValue.TryParse(named, out _)
                ? named
                : throw new McpException(
                    $"`content_type` is not a media type: {contentType}. Omit it to have the body's " +
                    $"own shape choose between {JsonMediaType} and {JsonPatchMediaType}.");
        }
        return IsJsonPatch(body) ? JsonPatchMediaType : JsonMediaType;
    }

    /// <summary>
    /// Whether the body is a JSON Patch document: a non-empty array of objects, each with an
    /// <c>op</c>. A body that does not parse is not one, and goes as <c>application/json</c> so
    /// Azure DevOps can say what is wrong with it.
    /// </summary>
    internal static bool IsJsonPatch(string? body)
    {
        if (body is null || !body.TrimStart().StartsWith('['))
        {
            return false;
        }
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return false;
        }
        return parsed is JsonArray array && array.Count > 0 &&
               array.All(element => element is JsonObject op && op.ContainsKey("op"));
    }

    /// <summary>
    /// Replaces every value Azure DevOps marked secret, wherever it sits in the response. The
    /// marker is the service's own: a variable is an object carrying <c>isSecret</c> beside its
    /// <c>value</c>, at definition scope, environment scope and inside a variable group alike. The
    /// key and the flag survive, so the answer is "there is one and you may not have it". The walk
    /// is over the parsed body rather than the endpoint, so a shape this server has never seen is
    /// masked on the same rule. Do not add a heuristic that masks anything that merely looks like
    /// a key: it would hide $(Payments.ApiKey) in a task input, which is what the caller needs to
    /// see.
    /// </summary>
    internal static JsonNode? Mask(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj.TryGetPropertyValue("isSecret", out var flag) &&
                    flag?.GetValueKind() == JsonValueKind.True &&
                    obj.ContainsKey("value"))
                {
                    obj["value"] = Redacted;
                }
                foreach (var property in obj.ToList())
                {
                    Mask(property.Value);
                }
                return node;
            case JsonArray array:
                foreach (var item in array)
                {
                    Mask(item);
                }
                return node;
            default:
                return node;
        }
    }

    /// <summary>
    /// A projection, not jq: dot-separated property names, <c>[]</c> to map over an array and
    /// <c>[n]</c> to index one. <c>value[].name</c>, <c>environments[].deployPhases[]</c>,
    /// <c>count</c>. A trailing brace list picks several paths per element and gives one object per
    /// element keyed by the paths as written: <c>value[].{id,definition.name}</c>. A row keeps
    /// whatever of its keys the element has, so rows stay aligned with the elements, which one call
    /// per field cannot promise: a mapped step drops the elements lacking the field. Anything it
    /// cannot express is a reason to read the whole response and narrow the request instead. A
    /// path that matches nothing yields null rather than an error, since "no such field" is an
    /// answer.
    /// </summary>
    internal static JsonNode? Filter(JsonNode? node, string filter)
    {
        Validate(filter);
        var (prefix, items) = SplitSelect(filter);
        var current = Walk(node, prefix);
        if (items is null || current is null)
        {
            return current;
        }
        if (current is JsonArray elements)
        {
            var rows = new JsonArray();
            foreach (var element in elements)
            {
                rows.Add(Row(element, items));
            }
            return rows.Any(r => r is JsonObject { Count: > 0 }) ? rows : null;
        }
        var row = Row(current, items);
        return row.Count > 0 ? row : null;
    }

    private static JsonObject Row(JsonNode? element, List<string> items)
    {
        var row = new JsonObject();
        foreach (var item in items)
        {
            if (Walk(element, item) is { } value)
            {
                row[item] = value;
            }
        }
        return row;
    }

    private static JsonNode? Walk(JsonNode? node, string path)
    {
        foreach (var segment in Segments(path))
        {
            node = Step(node, segment);
            if (node is null)
            {
                return null;
            }
        }
        return node;
    }

    /// <summary>
    /// Splits a trailing <c>{a,b.c}</c> off the path in front of it. Only that one form is
    /// accepted: one group, last, not nested, no empty item. Null items means no group.
    /// </summary>
    private static (string Prefix, List<string>? Items) SplitSelect(string filter)
    {
        var open = filter.IndexOf('{');
        if (open < 0)
        {
            return (filter, null);
        }
        var trimmed = filter.TrimEnd();
        var close = trimmed.IndexOf('}');
        var items = close > open
            ? trimmed[(open + 1)..close].Split(',').Select(i => i.Trim()).ToList()
            : [];
        if (close != trimmed.Length - 1 || trimmed.IndexOf('{', open + 1) >= 0 ||
            items.Count == 0 || items.Any(i => i.Length == 0))
        {
            throw new McpException(
                "`filter` accepts one brace list, as the last step and not nested, with no empty " +
                $"item: value[].{{id,buildNumber,definition.name}}. Rejected: {filter}");
        }
        return (filter[..open].TrimEnd().TrimEnd('.'), items);
    }

    /// <summary>
    /// The characters that mean this expression was written for a language this projection does not
    /// speak. A JMESPath multi-select with aliases (<c>value[].{id: id, name: name}</c>) is the one
    /// that arrives: split on its dots it yields fragments matching no property, so every
    /// <see cref="Step"/> misses and the result is empty exactly as an empty response is. Refusing
    /// the expression is the only way to tell those apart. Braces and commas are checked outside
    /// the one brace list <see cref="SplitSelect"/> accepts.
    /// </summary>
    private static readonly (char Char, string Means)[] Unsupported =
    [
        ('{', "a multi-select hash"),
        ('}', "a multi-select hash"),
        ('|', "a pipe"),
        ('?', "a filter expression"),
        ('*', "a wildcard"),
        ('@', "a current-node reference"),
        ('(', "a function call"),
        (')', "a function call"),
        (',', "a multi-select list"),
        (':', "a slice or a key alias"),
        ('\'', "a quoted literal"),
        ('"', "a quoted literal"),
        ('`', "a literal"),
    ];

    /// <summary>
    /// Refuses an expression this projection cannot evaluate, naming the construct and the subset
    /// that works. The tool calls this before it sends anything — the projection itself runs against
    /// the response, so a check left there refuses only after the request is paid for.
    /// <see cref="Filter"/> calls it too, so the rule holds for any other caller.
    /// </summary>
    internal static void Validate(string filter)
    {
        var (prefix, items) = SplitSelect(filter);
        IEnumerable<string> parts = items is null ? [prefix] : items.Prepend(prefix);
        foreach (var part in parts)
        {
            foreach (var (character, means) in Unsupported)
            {
                if (!part.Contains(character, StringComparison.Ordinal))
                {
                    continue;
                }
                throw new McpException(
                    $"`filter` contains '{character}', which reads as {means}. This is a projection, " +
                    "not jq or JMESPath: dot-separated property names, [] to map over an array, [n] to " +
                    "index one, and one trailing brace list of paths to pick several fields per " +
                    "element. So value[].name, environments[].deployPhases[], count, " +
                    $"value[].{{id,result,definition.name}}. Rejected: {filter}");
            }
        }
    }

    /// <summary>
    /// A successful response as the tool returns it. Three shapes, and only <c>status</c> and
    /// <c>url</c> are in all of them: parsed <c>json</c> when the body is JSON and fits
    /// <paramref name="maxChars"/>; <c>text</c> with <c>truncated: true</c> when it does not, or
    /// when the body is not JSON; and neither when there is no body at all, which is how a 204
    /// answers a write that worked (starting a pipeline stage, for one).
    /// </summary>
    internal static ApiResponseDto Shape(
        RawResponse raw, string url, string? filter, int maxChars, string? pointer)
    {
        var trimmed = raw.Body.TrimStart();
        var isJson = trimmed.Length > 0 && trimmed[0] is '{' or '[';
        if (!isJson)
        {
            var (text, truncated) = Text.Truncate(raw.Body, maxChars);
            return new ApiResponseDto(
                raw.Status, url, raw.ContentType, null,
                string.IsNullOrWhiteSpace(text) ? null : text, truncated,
                null, null, pointer);
        }

        var node = JsonNode.Parse(raw.Body);
        // Masking runs before the filter, so a projection cannot reach past it.
        var masked = Mask(node);
        var filtered = filter is { Length: > 0 };
        var projected = filtered ? Filter(masked, filter!) : masked;
        // A filter that matched nothing says so, and says what it was looking at. The projection is
        // syntactically fine here — the unevaluable ones are refused by Filter before this point —
        // so the answer the caller needs is which of the two empties this is.
        var missed = filtered && projected is null;
        var shape = missed ? Describe(masked) : null;
        var json = projected?.ToJsonString() ?? "null";
        return json.Length > maxChars
            ? new ApiResponseDto(
                raw.Status, url, raw.ContentType, null, Text.Cut(json, maxChars), true,
                null, null, pointer)
            : new ApiResponseDto(
                raw.Status, url, raw.ContentType,
                JsonSerializer.SerializeToElement(projected), null, null,
                missed ? false : null, shape, pointer);
    }

    /// <summary>
    /// A one-line pointer at the typed tool that already answers this path, or null when none does.
    /// The tools that resolve where a release stage deploys are not reached from their own
    /// descriptions, because nothing sends a caller to read them; the escape hatch is the path a
    /// caller is already on, so the pointer rides along with it and with its 400.
    /// </summary>
    internal static string? Pointer(string path, string? filter)
    {
        var normalized = "/" + path.TrimStart('/');
        if (normalized.Contains("/_apis/distributedtask/deploymentgroups", StringComparison.OrdinalIgnoreCase))
        {
            return "list_deployment_groups returns these groups and their machines typed, and " +
                   "get_release_definition_targets answers which machines a given release stage " +
                   "would deploy to right now, tags resolved. Note a deployment group id is not a " +
                   "queue id and not an agent pool id; the three are different resources that all " +
                   "carry small integers.";
        }
        // The definition itself is a legitimate raw read. It is the deployment-targeting corner of
        // it, where a caller is chasing phases and tags by hand, that has a tool.
        if (normalized.Contains("/_apis/release/definitions/", StringComparison.OrdinalIgnoreCase) &&
            filter is { Length: > 0 } &&
            (filter.Contains("deploymentInput", StringComparison.OrdinalIgnoreCase) ||
             filter.Contains("deployPhases", StringComparison.OrdinalIgnoreCase)))
        {
            return "get_release_definition_targets resolves this definition's stages to the " +
                   "machines their tags select, in deploy order, without walking deployPhases by " +
                   "hand. get_release_definition returns the definition itself typed.";
        }
        if (normalized.Contains("/_apis/tfvc/", StringComparison.OrdinalIgnoreCase))
        {
            return "get_changesets reads several changesets with the paths they changed in one call, " +
                   "list_changesets finds them under a $/ path or in an id range, read_tfvc_file reads " +
                   "a file or folder at a changeset or shelveset, and get_shelveset reads a shelveset. " +
                   "TFVC routes are organization-scoped: no project prefix.";
        }
        if (normalized.Contains("/_apis/build/definitions", StringComparison.OrdinalIgnoreCase))
        {
            return "get_build_definition returns a build definition typed: steps with their inputs, " +
                   "TFVC mappings, triggers and variables. search_build_definitions finds which " +
                   "definitions map a path, run a task or set a value, in one call.";
        }
        if (normalized.Contains("/_apis/build/builds/", StringComparison.OrdinalIgnoreCase) &&
            normalized.Contains("/stages/", StringComparison.OrdinalIgnoreCase))
        {
            return "run_stage starts a manually triggered stage, or with retry=true reruns one, by " +
                   "its name or display name, and reads its state back from the timeline.";
        }
        if (normalized.Contains("/_apis/pipelines/", StringComparison.OrdinalIgnoreCase) &&
            normalized.EndsWith("/preview", StringComparison.OrdinalIgnoreCase))
        {
            return "preview_pipeline compiles a pipeline on a branch, with an optional YAML override " +
                   "and template parameters, and summarizes each stage's trigger, dependsOn and condition.";
        }
        if (normalized.Contains("/_apis/policy/evaluations", StringComparison.OrdinalIgnoreCase))
        {
            return "get_pull_request_policies reads a pull request's policies from its id alone, and " +
                   "wait_for_pull_request with until=policies waits for the blocking ones to settle.";
        }
        if (normalized.Contains("/_apis/git/", StringComparison.OrdinalIgnoreCase) &&
            normalized.EndsWith("/pullrequests", StringComparison.OrdinalIgnoreCase))
        {
            return "create_pull_request opens a pull request with work items, reviewers and " +
                   "auto-complete, and returns its web link; list_pull_requests lists them.";
        }
        return null;
    }

    /// <summary>
    /// What the response looked like before the projection ran, reported when it matched nothing.
    /// Without it an empty answer cannot be told from an empty resource.
    /// </summary>
    internal static string Describe(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Count == 0
            ? "an empty object"
            : $"an object with keys: {string.Join(", ", obj.Select(p => p.Key).Take(20))}" +
              (obj.Count > 20 ? $" (+{obj.Count - 20} more)" : ""),
        JsonArray array => array.Count == 0
            ? "an empty array"
            : $"an array of {array.Count}",
        null => "null",
        _ => "a scalar",
    };

    private static IEnumerable<string> Segments(string filter)
    {
        foreach (var part in filter.Trim().TrimStart('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part;
            while (name.EndsWith(']') && name.LastIndexOf('[') is var open and >= 0)
            {
                var index = name[open..];
                name = name[..open];
                if (name.Length > 0)
                {
                    yield return name;
                    name = "";
                }
                yield return index;
            }
            if (name.Length > 0)
            {
                yield return name;
            }
        }
    }

    private static JsonNode? Step(JsonNode? node, string segment)
    {
        if (segment == "[]")
        {
            if (node is not JsonArray array)
            {
                return null;
            }
            // Flatten one level so a chain reads as one list. A named step over a mapped array
            // produces an array per element, so environments[].deployPhases[] would otherwise be
            // a list of lists and every step after it another nesting deeper.
            var flattened = new JsonArray();
            foreach (var item in array)
            {
                if (item is JsonArray inner)
                {
                    foreach (var nested in inner.ToList())
                    {
                        flattened.Add(nested?.DeepClone());
                    }
                }
                else
                {
                    flattened.Add(item?.DeepClone());
                }
            }
            return flattened;
        }
        if (segment.StartsWith('[') && segment.EndsWith(']'))
        {
            return int.TryParse(segment[1..^1], out var index) && node is JsonArray a &&
                   index >= 0 && index < a.Count
                ? a[index]?.DeepClone()
                : null;
        }
        // A named step over a mapped array applies to every element, so value[].name means "the
        // name of each" rather than "the name of the array".
        if (node is JsonArray mapped)
        {
            var picked = new JsonArray();
            foreach (var item in mapped)
            {
                if (Step(item, segment) is { } value)
                {
                    picked.Add(value);
                }
            }
            // Nothing matched is null, the same answer a missed property gives on an object. An
            // empty array here would say "the field is there and holds nothing", which is a
            // different fact and the one the documented contract does not promise.
            return picked.Count > 0 ? picked : null;
        }
        return node is JsonObject obj && obj.TryGetPropertyValue(segment, out var property)
            ? property?.DeepClone()
            : null;
    }
}
