using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzureDevOpsMcp;

// ----------------------------------------------------------------------- wire models
//
// Shapes as Azure DevOps returns them. Everything is nullable because fields documented as
// present are often absent anyway (older API versions, partial `fields` projections, records the
// caller cannot see), and assuming presence throws NullReferenceException at a user.

internal sealed record ListResponse<T>(int Count, List<T>? Value);

internal sealed record WireIdentity(
    string? DisplayName, string? UniqueName, string? Id,
    // connectionData names the signed-in user this way instead. Defaulted so it binds by name
    // without disturbing positional construction elsewhere.
    string? ProviderDisplayName = null);

internal sealed record WireConnectionData(WireIdentity? AuthenticatedUser);

internal sealed record WireProject(
    string? Id, string? Name, string? Description, string? State, string? Visibility,
    DateTimeOffset? LastUpdateTime);

internal sealed record WireProjectRef(string? Id, string? Name);

internal sealed record WireRepo(
    string? Id, string? Name, string? DefaultBranch, string? WebUrl, bool? IsDisabled,
    WireProjectRef? Project);

internal sealed record WireReviewer(string? DisplayName, string? UniqueName, int? Vote, bool? IsRequired);

internal sealed record WirePullRequest(
    int PullRequestId, string? Title, string? Description, string? Status, WireIdentity? CreatedBy,
    DateTimeOffset? CreationDate, DateTimeOffset? ClosedDate, string? SourceRefName, string? TargetRefName,
    bool? IsDraft, string? MergeStatus, WireRepo? Repository, List<WireReviewer>? Reviewers,
    // Defaulted so they bind by name without disturbing positional construction elsewhere.
    WireIdentity? AutoCompleteSetBy = null, WireCompletionOptions? CompletionOptions = null);

/// <summary>How a pull request completes, stored on it whether or not auto-complete is set.</summary>
internal sealed record WireCompletionOptions(string? MergeStrategy, bool? DeleteSourceBranch);

/// <summary>A git item read with includeContent=true. The content is the file's text.</summary>
internal sealed record WireGitItem(
    string? Path, string? Content = null, bool? IsFolder = null, string? GitObjectType = null);

/// <summary>
/// One changed path between two commits. A rename carries the path it came from in
/// <c>sourceServerItem</c> (and on some versions <c>originalPath</c>), and both sides count.
/// </summary>
internal sealed record WireGitChange(
    WireGitItem? Item, string? ChangeType, string? SourceServerItem = null, string? OriginalPath = null);

/// <summary><c>allChangesIncluded</c> is false when <c>$top</c> cut the list.</summary>
internal sealed record WireCommitDiffs(bool? AllChangesIncluded, List<WireGitChange>? Changes);

internal sealed record WireResourceRef(string? Id, string? Url);

/// <summary>
/// One policy's evaluation against a pull request. <c>context</c> is per policy type: a build
/// policy carries <c>buildId</c> and <c>isExpired</c> there.
/// </summary>
internal sealed record WirePolicyEvaluation(
    string? EvaluationId, string? Status, WirePolicyConfiguration? Configuration,
    Dictionary<string, JsonElement>? Context);

internal sealed record WirePolicyConfiguration(
    int Id, bool? IsBlocking, bool? IsEnabled, WirePolicyType? Type,
    Dictionary<string, JsonElement>? Settings);

internal sealed record WirePolicyType(string? Id, string? DisplayName);

/// <summary>What the pipelines preview endpoint answers: the YAML after every template expanded.</summary>
internal sealed record WirePipelinePreview(string? FinalYaml);

internal sealed record WireFilePosition(int? Line, int? Offset);

internal sealed record WireThreadContext(
    string? FilePath, WireFilePosition? RightFileStart, WireFilePosition? LeftFileStart);

internal sealed record WireComment(
    int Id, int? ParentCommentId, WireIdentity? Author, string? Content, string? CommentType,
    DateTimeOffset? PublishedDate, bool? IsDeleted);

internal sealed record WireThread(
    int Id, string? Status, List<WireComment>? Comments, WireThreadContext? ThreadContext, bool? IsDeleted);

internal sealed record WireRelation(string? Rel, string? Url, Dictionary<string, JsonElement>? Attributes);

internal sealed record WireWorkItem(
    int Id, Dictionary<string, JsonElement>? Fields, List<WireRelation>? Relations, string? Url);

/// <summary>
/// One entry of a work item's <c>updates</c>, oldest first. Only the fields that changed are
/// present. The update's own time is <c>System.ChangedDate</c>'s new value: <c>revisedDate</c> is
/// when the *next* update replaced this one, and 9999-01-01 on the latest.
/// </summary>
internal sealed record WireWorkItemUpdate(
    int Rev, WireIdentity? RevisedBy, Dictionary<string, WireFieldChange>? Fields, WireRelationChanges? Relations);

internal sealed record WireFieldChange(JsonElement? OldValue, JsonElement? NewValue);

internal sealed record WireRelationChanges(List<WireRelation>? Added, List<WireRelation>? Removed);

internal sealed record WireIteration(string? Name, string? Path);

internal sealed record WiqlRef(int Id);

internal sealed record WiqlResult(List<WiqlRef>? WorkItems);

internal sealed record WireWorkItemComment(
    int Id, string? Text, WireIdentity? CreatedBy, DateTimeOffset? CreatedDate,
    DateTimeOffset? ModifiedDate, bool? IsDeleted);

internal sealed record WireWorkItemComments(List<WireWorkItemComment>? Comments, int? TotalCount);

internal sealed record WirePipeline(int Id, string? Name, string? Folder, int? Revision);

internal sealed record WireBuildDefinition(int Id, string? Name);

/// <summary>
/// A pipeline run as the build API returns it. A run id and a build id are the same number. Runs
/// are read through the build endpoints: they take a run id without its pipeline id, filter and
/// page properly, and carry the timeline.
/// </summary>
internal sealed record WireBuild(
    int Id, string? BuildNumber, string? Status, string? Result, DateTimeOffset? QueueTime,
    DateTimeOffset? StartTime, DateTimeOffset? FinishTime, string? SourceBranch,
    WireBuildDefinition? Definition, WireIdentity? RequestedFor, WireProjectRef? Project,
    // Defaulted so they bind by name without disturbing positional construction elsewhere.
    // sourceVersion is the changeset number as a bare string for TFVC, a commit SHA for git.
    string? SourceVersion = null,
    WireBuildRepositoryRef? Repository = null,
    string? Reason = null);

internal sealed record WireBuildRepositoryRef(string? Id, string? Name, string? Type);

internal sealed record WireIssue(string? Type, string? Category, string? Message);

internal sealed record WireLogRef(int Id, string? Url);

internal sealed record WireTimelineRecord(
    string? Id, string? ParentId, string? Type, string? Name, string? State, string? Result,
    DateTimeOffset? StartTime, DateTimeOffset? FinishTime, int? ErrorCount, int? WarningCount,
    List<WireIssue>? Issues, WireLogRef? Log, int? Order,
    // A stage's `identifier` is its reference name (Deploy_QA), which the stages endpoint takes;
    // `name` is its display name. Defaulted so positional construction elsewhere is undisturbed.
    string? Identifier = null, int? Attempt = null);

internal sealed record WireTimeline(List<WireTimelineRecord>? Records);

// `encoding` is a code page: 65001 or 1252 for text, -1 for a binary file, -3 for a folder.
internal sealed record WireTfvcItem(
    string? Path, int? Version = null, bool? IsFolder = null, int? Encoding = null, long? Size = null);

// `sourceServerItem` is where a branched, merged or renamed item came from.
internal sealed record WireTfvcChange(WireTfvcItem? Item, string? ChangeType, string? SourceServerItem = null);

internal sealed record WireTfvcItemContent(string? Content);

internal sealed record WireTfvcWorkItem(int Id, string? Title, string? WorkItemType, string? State);

/// <summary>
/// One changeset read by id. <c>maxChangeCount</c> bounds <c>changes</c> and the service says
/// whether it cut them in <c>hasMoreChanges</c>; a listing carries no changes and cuts the comment.
/// </summary>
internal sealed record WireTfvcChangeset(
    int ChangesetId, WireIdentity? Author, DateTimeOffset? CreatedDate, string? Comment,
    bool? CommentTruncated = null, List<WireTfvcChange>? Changes = null, bool? HasMoreChanges = null,
    List<WireTfvcWorkItem>? WorkItems = null);

/// <summary>A shelveset's id is "name;owner id", and its name is unique per owner only.</summary>
internal sealed record WireShelveset(
    string? Name, string? Id, WireIdentity? Owner, DateTimeOffset? CreatedDate, string? Comment,
    List<WireTfvcChange>? Changes = null, List<WireTfvcWorkItem>? WorkItems = null);

internal sealed record WireTfvcChangesetRef(
    int ChangesetId, WireIdentity? Author, DateTimeOffset? CreatedDate, string? Comment);

// Release Management (classic release pipelines). These live on the vsrm host (see
// Deployments.VsrmBaseUrl). The artifact reference is stringly typed: definitionReference carries
// name/id pairs whose ids are numbers serialized as strings.

internal sealed record WireReleaseDefEnvironment(int Id, string? Name, int? Rank);

internal sealed record WireReleaseDefinition(
    int Id, string? Name, List<WireReleaseDefEnvironment>? Environments, string? Path = null);

internal sealed record WireReleaseEnvRef(int? DefinitionEnvironmentId, string? Name);

internal sealed record WireReleaseRef(int Id, string? Name);

internal sealed record WireDeployment(
    int Id, WireReleaseRef? Release, WireReleaseEnvRef? ReleaseEnvironment,
    DateTimeOffset? CompletedOn, string? DeploymentStatus);

internal sealed record WireArtifactPart(string? Id, string? Name);

internal sealed record WireArtifactDefinitionReference(WireArtifactPart? Definition, WireArtifactPart? Version);

internal sealed record WireReleaseArtifact(
    string? Alias, string? Type, bool? IsPrimary, WireArtifactDefinitionReference? DefinitionReference);

// A release read whole. `environments` needs $expand=environments on the listing and always
// arrives on a single release. The per-task detail inside deploySteps needs $expand=tasks; without
// it releaseDeployPhases comes back empty and a failed deployment looks unexplained. The fields
// after Artifacts are defaulted so deployment_status, which asks for none, still constructs.
internal sealed record WireRelease(
    int Id, string? Name, List<WireReleaseArtifact>? Artifacts,
    string? Status = null, string? Reason = null, string? Description = null,
    DateTimeOffset? CreatedOn = null, WireIdentity? CreatedBy = null,
    List<WireReleaseEnvironment>? Environments = null, WireReleaseRef? ReleaseDefinition = null);

internal sealed record WireReleaseEnvironment(
    int Id, string? Name, string? Status, int? Rank, int? DefinitionEnvironmentId,
    string? TriggerReason, List<WireDeploymentAttempt>? DeploySteps,
    List<WireReleaseApproval>? PreDeployApprovals, List<WireReleaseApproval>? PostDeployApprovals);

/// <summary>
/// One try at deploying a stage. A redeploy adds an attempt instead of replacing the last one, so
/// what happened this time is the highest <c>attempt</c>, not the first in the list.
/// </summary>
internal sealed record WireDeploymentAttempt(
    int Attempt, int? DeploymentId, string? Status, string? OperationStatus,
    DateTimeOffset? QueuedOn, DateTimeOffset? LastModifiedOn, string? Reason,
    WireIdentity? RequestedFor, List<WireReleaseDeployPhase>? ReleaseDeployPhases);

internal sealed record WireReleaseDeployPhase(
    string? Name, string? PhaseType, int? Rank, string? Status, DateTimeOffset? StartedOn,
    List<WireDeploymentJob>? DeploymentJobs);

internal sealed record WireDeploymentJob(WireReleaseTask? Job, List<WireReleaseTask>? Tasks);

internal sealed record WireReleaseTask(
    int Id, string? Name, string? Status, int? Rank, string? AgentName,
    DateTimeOffset? StartTime, DateTimeOffset? FinishTime, string? LogUrl,
    List<WireReleaseIssue>? Issues);

/// <summary>
/// Not <see cref="WireIssue"/>: the build timeline spells this field <c>type</c> and Release
/// Management spells it <c>issueType</c>, so one record cannot bind both.
/// </summary>
internal sealed record WireReleaseIssue(string? IssueType, string? Message);

internal sealed record WireReleaseApproval(
    int Id, string? Status, string? ApprovalType, WireIdentity? Approver, WireIdentity? ApprovedBy,
    DateTimeOffset? CreatedOn, DateTimeOffset? ModifiedOn, string? Comments, bool? IsAutomated,
    int? Rank, int? Attempt, WireReleaseRef? Release, WireReleaseRef? ReleaseEnvironment);

// A release definition read whole (the by-id endpoint; the listing returns a summary): variables
// at two scopes, the variable groups it pulls in, and per environment the phases and their tasks
// with inputs. A variable is a map entry name -> {value,isSecret,allowOverride}; `variableGroups`
// is a list of bare ids at both scopes, and the names cost a second request.

internal sealed record WireReleaseVariable(string? Value, bool? IsSecret, bool? AllowOverride);

internal sealed record WireReleaseDefinitionDetail(
    int Id, string? Name, string? Path, string? Description, int? Revision,
    Dictionary<string, WireReleaseVariable>? Variables, List<int>? VariableGroups,
    List<WireReleaseDefEnvironmentDetail>? Environments, List<WireReleaseArtifact>? Artifacts);

internal sealed record WireReleaseDefEnvironmentDetail(
    int Id, string? Name, int? Rank,
    Dictionary<string, WireReleaseVariable>? Variables, List<int>? VariableGroups,
    List<WireDeployPhase>? DeployPhases);

internal sealed record WireDeployPhase(
    string? Name, int? Rank, string? PhaseType, List<WireWorkflowTask>? WorkflowTasks,
    WireDeploymentInput? DeploymentInput = null);

/// <summary>
/// Where a phase runs. <c>queueId</c> is a deployment group on a <c>machineGroupBasedDeployment</c>
/// phase and an agent queue on an <c>agentBasedDeployment</c> phase; only <c>phaseType</c> tells
/// them apart. <c>tags</c> pick machines in the group: a machine needs all of them, case does not
/// matter, and no tags means every machine (see <see cref="Targeting"/>).
/// </summary>
internal sealed record WireDeploymentInput(
    int? QueueId, List<string>? Tags, string? DeploymentHealthOption, int? HealthPercent,
    int? TimeoutInMinutes, string? Condition);

// Deployment groups: the machines classic release stages deploy to, on the task agent service at
// distributedtask/deploymentgroups, project-scoped on the core host. They are not the ADO
// Environments that YAML pipelines deploy to (WireEnvironmentInstance), which sit next to them
// under distributedtask/environments. The listing rejects $expand=machines (400, "no longer
// supported"); only the by-id read returns machines.
//
// Agent capabilities are left out: they are the agent's own environment variables, unmarked as
// secret and carrying a license key on a real agent. No tool calls the endpoint that returns them.

internal sealed record WireDeploymentGroup(
    int Id, string? Name, string? Description, int? MachineCount, List<WireDeploymentMachine>? Machines);

internal sealed record WireDeploymentMachine(int Id, List<string>? Tags, WireDeploymentAgent? Agent);

internal sealed record WireDeploymentAgent(
    int Id, string? Name, string? Version, string? OsDescription, bool? Enabled, string? Status);

/// <summary>
/// One configured task. Not <see cref="WireReleaseTask"/>, which is a task as it ran: this one is
/// flat (<c>taskId</c>/<c>version</c>, no nested task reference) and carries the <c>inputs</c>
/// that say which files a transform touches.
/// </summary>
internal sealed record WireWorkflowTask(
    string? TaskId, string? Version, string? Name, bool? Enabled, string? Condition,
    Dictionary<string, string?>? Inputs);

/// <summary>A variable group as the task agent service lists it. Its variables are never read.</summary>
internal sealed record WireVariableGroup(int Id, string? Name);

internal sealed record WireBuildRepository(string? Type, string? Name, Dictionary<string, string>? Properties);

/// <summary>
/// A build definition read individually, or listed with <c>includeAllProperties=true</c>, which
/// returns the same shape. The pipelines listing (WirePipeline) has none of it. A variable group
/// arrives embedded with its variables; only the id and name are ever read.
/// </summary>
internal sealed record WireBuildDefinitionDetail(
    int Id, string? Name, WireBuildRepository? Repository,
    string? Path = null, int? Revision = null, WireDefinitionRef? DraftOf = null,
    WireBuildQueue? Queue = null, WireBuildProcess? Process = null,
    Dictionary<string, WireReleaseVariable>? Variables = null,
    List<WireVariableGroup>? VariableGroups = null, List<WireBuildTrigger>? Triggers = null);

internal sealed record WireDefinitionRef(int Id, string? Name);

internal sealed record WireBuildQueue(int? Id, string? Name, WireDefinitionRef? Pool);

/// <summary><c>type</c> 1 is the designer, 2 is YAML, whose steps live in the file, not here.</summary>
internal sealed record WireBuildProcess(int? Type, string? YamlFilename, List<WireBuildPhase>? Phases);

internal sealed record WireBuildPhase(string? Name, string? Condition, List<WireBuildStep>? Steps);

/// <summary>A designer step. It names its task by id only; the name comes from the task catalog.</summary>
internal sealed record WireBuildStep(
    string? DisplayName, bool? Enabled, string? Condition, WireBuildTaskRef? Task,
    Dictionary<string, string?>? Inputs);

internal sealed record WireBuildTaskRef(string? Id, string? VersionSpec);

/// <summary>
/// One trigger. <c>triggerType</c> decides which fields mean anything: branch and path filters for
/// continuousIntegration and gatedCheckIn, <c>schedules</c> for schedule.
/// </summary>
internal sealed record WireBuildTrigger(
    string? TriggerType, List<string>? BranchFilters, List<string>? PathFilters, bool? BatchChanges,
    List<WireBuildSchedule>? Schedules);

internal sealed record WireBuildSchedule(
    List<string>? BranchFilters, string? TimeZoneId, int? StartHours, int? StartMinutes,
    JsonElement? DaysToBuild);

/// <summary>An entry of the task catalog, <c>_apis/distributedtask/tasks</c>.</summary>
internal sealed record WireTaskDefinition(string? Id, string? Name);

// Pipeline (modern/YAML) deployables. Deployments into an ADO Environment arrive as
// distributedtask environmentdeploymentrecords, newest first. A record's `owner` is the run
// (= build) that performed it; `definition` is the pipeline it belongs to.

internal sealed record WireEnvironmentInstance(int Id, string? Name);

internal sealed record WireEnvRecordRef(int Id, string? Name);

internal sealed record WireEnvDeploymentRecord(
    long Id, string? Result, WireEnvRecordRef? Definition, WireEnvRecordRef? Owner,
    DateTimeOffset? FinishTime);

internal sealed record WireGitAuthor(string? Name, string? Email, DateTimeOffset? Date);

internal sealed record WireGitCommitRef(string? CommitId, WireGitAuthor? Author, string? Comment);

// Search (code, work item, wiki). These arrive from the almsearch host (see Search.BaseUrl) and
// mark matched terms with <highlighthit>, stripped before output.

internal sealed record WireSearchRepository(string? Name, string? Id, string? Type);

internal sealed record WireSearchVersion(string? BranchName, string? ChangeId);

internal sealed record WireCodeHit(int? CharOffset, int? Length, int? Line, int? Column, string? CodeSnippet);

internal sealed record WireCodeMatches(List<WireCodeHit>? Content, List<WireCodeHit>? FileName);

internal sealed record WireCodeResult(
    string? FileName, string? Path, WireCodeMatches? Matches, WireProjectRef? Project,
    WireSearchRepository? Repository, List<WireSearchVersion>? Versions);

internal sealed record WireCodeSearchResponse(int Count, List<WireCodeResult>? Results);

internal sealed record WireSearchHit(string? FieldReferenceName, List<string>? Highlights);

internal sealed record WireWorkItemSearchResult(
    WireProjectRef? Project, Dictionary<string, string?>? Fields, List<WireSearchHit>? Hits);

internal sealed record WireWorkItemSearchResponse(int Count, List<WireWorkItemSearchResult>? Results);

internal sealed record WireWikiRef(string? Id, string? Name, string? MappedPath, string? Version);

internal sealed record WireWikiResult(
    string? FileName, string? Path, WireProjectRef? Project, WireWikiRef? Wiki, List<WireSearchHit>? Hits);

internal sealed record WireWikiSearchResponse(int Count, List<WireWikiResult>? Results);

internal sealed record WireTeam(string? Id, string? Name, string? Description);

internal sealed record WireWorkItemType(string? Name, string? ReferenceName);

/// <summary>
/// An identity as the vssps identity service returns it (see <see cref="Writes.VsspsBaseUrl"/>).
/// The account (UPN) sits in <c>properties</c> inside a <c>{$type, $value}</c> envelope, unwrapped
/// by <see cref="Writes.IdentityValue"/>.
/// </summary>
internal sealed record WireIdentitySearchResult(
    string? Id, string? ProviderDisplayName, string? CustomDisplayName,
    Dictionary<string, JsonElement>? Properties, bool? IsActive);

internal sealed record WireTeamFieldValue(string? Value, bool? IncludeChildren);

internal sealed record WireTeamFieldValues(string? DefaultValue, List<WireTeamFieldValue>? Values);

// ------------------------------------------------------------------------ output DTOs
//
// Shaped for a model's context window: uninteresting fields are null and the serializer
// (configured in Program.cs) omits nulls.

public sealed record ProjectDto(string? Id, string? Name, string? Description, string? State, string? Visibility);

public sealed record RepoDto(string? Id, string? Name, string? DefaultBranch, bool? Disabled);

public sealed record PullRequestDto(
    int Id,
    string? Title,
    string? Status,
    string? Repo,
    string? CreatedBy,
    DateTimeOffset? Created,
    string? SourceBranch,
    string? TargetBranch,
    bool? Draft,
    string? MergeStatus,
    List<ReviewerDto>? Reviewers);

public sealed record ReviewerDto(string? Name, string? Vote, bool? Required);

/// <summary>Envelope for pull request listings: hasMore is omitted when the whole list was returned.</summary>
public sealed record PullRequestsResult(List<PullRequestDto> PullRequests, bool? HasMore);

public sealed record PullRequestDetailDto(
    int Id,
    string? Title,
    string? Status,
    string? Repo,
    string? CreatedBy,
    DateTimeOffset? Created,
    DateTimeOffset? Closed,
    string? SourceBranch,
    string? TargetBranch,
    bool? Draft,
    string? MergeStatus,
    string? Description,
    bool? Truncated,
    List<ReviewerDto>? Reviewers,
    List<ThreadDto>? Threads,
    // True when max_threads cut the list short.
    bool? MoreThreads,
    SkippedDto? Skipped,
    string? WebUrl,
    // Who set auto-complete, when it is set, and how the pull request will complete.
    string? AutoCompleteSetBy = null,
    string? MergeStrategy = null,
    bool? DeleteSourceBranch = null,
    // The work items linked to it, reported by create_pull_request, which links them.
    List<int>? WorkItems = null);

/// <summary>
/// One policy evaluated against a pull request. <c>blocking</c> is present only on a policy that
/// stops completion; <c>buildId</c> is the run a build policy queued, for wait_for_pipeline_run.
/// </summary>
public sealed record PolicyDto(string? Name, string? Status, bool? Blocking, int? BuildId, bool? Expired);

/// <summary>
/// A pull request's policies and one verdict over the blocking ones: <c>passed</c>,
/// <c>failed</c>, <c>pending</c>, or <c>none</c> when no policy has been evaluated at all.
/// </summary>
public sealed record PullRequestPoliciesDto(
    int PullRequestId, string? Status, string Verdict, List<PolicyDto>? Policies, string? WebUrl);

public sealed record ThreadDto(int Id, string? Status, string? FilePath, int? Line, List<CommentDto> Comments);

public sealed record CommentDto(
    int Id, string? Author, DateTimeOffset? Created, string? Type, string? Body, bool? Truncated);

/// <summary>
/// A work item as a query row. No <c>webUrl</c>: the link is the org and project this server is
/// pinned to plus the id, so carrying it on every row of every listing pays for a string the
/// caller can already build.
/// </summary>
public sealed record WorkItemDto(
    int Id,
    string? Type,
    string? Title,
    string? State,
    string? AssignedTo,
    DateTimeOffset? Changed,
    string? AreaPath,
    string? IterationPath,
    List<string>? Tags,
    int? Priority,
    Dictionary<string, string>? Fields = null);

/// <summary>
/// Envelope for work item queries. <c>wiql</c> is the query the server built from the filter
/// arguments, echoed back so it can be refined and passed straight to the `wiql` parameter. Null
/// when the caller supplied the query.
/// </summary>
public sealed record WorkItemsResult(List<WorkItemDto> WorkItems, bool? HasMore, string? Wiql);

public sealed record WorkItemDetailDto(
    int Id,
    string? Type,
    string? Title,
    string? State,
    string? Reason,
    string? AssignedTo,
    string? CreatedBy,
    DateTimeOffset? Created,
    DateTimeOffset? Changed,
    string? AreaPath,
    string? IterationPath,
    List<string>? Tags,
    int? Priority,
    double? OriginalEstimate,
    double? RemainingWork,
    double? CompletedWork,
    double? StoryPoints,
    double? Effort,
    string? Description,
    string? ReproSteps,
    string? AcceptanceCriteria,
    bool? Truncated,
    List<RelationDto>? Relations,
    List<CommentDto>? Comments,
    SkippedDto? Skipped,
    string? WebUrl,
    Dictionary<string, string>? Fields = null,
    List<int>? Linked = null);

/// <summary>
/// Envelope for a batched work item read. <c>notFound</c> lists the ids the service had nothing
/// for, which the batch endpoint would otherwise answer by silently returning fewer items than
/// were asked for. It is omitted when every id resolved.
/// </summary>
public sealed record WorkItemBatchResult(List<WorkItemDetailDto> WorkItems, List<int>? NotFound);

public sealed record RelationDto(string? Type, string? Name, int? WorkItemId, string? Url);

/// <summary>
/// A work item's history, newest first, within the window asked for. <c>hasMore</c> says
/// <c>limit</c> cut it.
/// </summary>
public sealed record WorkItemHistoryDto(
    int Id, string? Title, List<WorkItemChangeDto> Changes, bool? HasMore, SkippedDto? Skipped);

public sealed record WorkItemHistoryResult(List<WorkItemHistoryDto> WorkItems, List<int>? NotFound);

/// <summary>
/// One update: who, when, and what changed. <c>comment</c> is the discussion entry added in it,
/// as plain text. <c>linked</c>/<c>unlinked</c> are relations added and removed.
/// </summary>
public sealed record WorkItemChangeDto(
    int Rev, string? By, DateTimeOffset? Date, Dictionary<string, FieldChangeDto>? Fields,
    string? Comment, bool? Truncated, List<LinkChangeDto>? Linked, List<LinkChangeDto>? Unlinked);

/// <summary>
/// A field's old and new value as text. A long rich-text field (a description, repro steps)
/// carries only its new value, converted and cut at <c>body_limit</c>: that it changed is the news,
/// and both versions in full would be most of the answer.
/// </summary>
public sealed record FieldChangeDto(string? From, string? To, bool? Truncated);

/// <summary>
/// A relation added or removed: another work item by id, a TFVC changeset, a build or a git commit
/// by its number or hash, and anything else by its url. <c>name</c> is the link's own name, such
/// as Parent or Fixed in Changeset.
/// </summary>
public sealed record LinkChangeDto(
    string? Name, int? WorkItemId, int? Changeset, int? Build, string? Commit, string? Url);

public sealed record PipelineDto(int Id, string? Name, string? Folder);

/// <summary>
/// <c>sourceVersion</c> is what the run was built from: a changeset number in a TFVC repository, a
/// commit SHA in git. <c>changeset</c> repeats it as a number when it is one, which is the form
/// that compares and sorts and the answer to "what is deployed" in a TFVC organization. Which of
/// the two is interesting depends on the repository, so both are carried and the null falls away.
/// </summary>
public sealed record PipelineRunDto(
    int Id, string? Name, string? State, string? Result, DateTimeOffset? Created,
    DateTimeOffset? Finished, string? Branch, string? RequestedFor,
    string? SourceVersion = null, int? Changeset = null,
    // Omitted when the caller named exactly one pipeline, whose rows would all repeat it.
    string? Pipeline = null,
    // Omitted for the CI trigger reasons, which are most rows.
    string? Reason = null);

/// <summary>Envelope for run listings: hasMore is omitted when the whole list was returned.</summary>
public sealed record PipelineRunsResult(List<PipelineRunDto> Runs, bool? HasMore);

/// <summary>
/// The run exactly as <c>get_pipeline_run</c> reports it, with the wait alongside. <c>TimedOut</c>
/// is present only when the wait gave up, so a caller can tell "it failed" from "not finished".
/// </summary>
public sealed record PipelineRunWaitResult(
    PipelineRunDetailDto Run,
    int WaitedSeconds,
    bool? TimedOut);

/// <summary>
/// Shaped like <see cref="PipelineRunWaitResult"/>: the pull request as <c>get_pull_request</c>
/// reports it, with <c>TimedOut</c> present only when the wait gave up.
/// </summary>
public sealed record PullRequestWaitResult(
    PullRequestDetailDto PullRequest,
    int WaitedSeconds,
    bool? TimedOut,
    // Present when the wait was for the policies rather than for the pull request to close.
    PullRequestPoliciesDto? Policies = null);

/// <summary>
/// A stage of a run after <c>run_stage</c> asked it to start. <c>before</c> is the state it was in
/// beforehand; <c>unchanged</c> says the timeline had not moved off it by the time this returned,
/// so the caller does not take the request for the start.
/// </summary>
public sealed record StageRunResult(
    int RunId, string Stage, string? Name, string? State, string? Result, int? Attempt,
    string Before, bool? Unchanged, string? WebUrl);

/// <summary>
/// One stage of a compiled pipeline. <c>dependsOn</c> absent means it depends on nothing;
/// <c>dependsOnImplicit</c> marks the previous stage filled in because the YAML named none,
/// which is what Azure DevOps does with a stage that leaves <c>dependsOn</c> out.
/// </summary>
public sealed record PreviewStageDto(
    string Stage, string? DisplayName, string? Trigger, List<string>? DependsOn,
    bool? DependsOnImplicit, string? Condition);

/// <summary>A pipeline compiled without running it. <c>yaml</c> is present only when asked for.</summary>
public sealed record PipelinePreviewResult(
    int PipelineId, string? Pipeline, string? Branch, List<PreviewStageDto>? Stages,
    int YamlLines, string? Yaml, bool? Truncated);

public sealed record PipelineRunDetailDto(
    int Id,
    string? Name,
    string? Pipeline,
    string? State,
    string? Result,
    DateTimeOffset? Created,
    DateTimeOffset? Finished,
    string? Branch,
    string? RequestedFor,
    List<FailedStepDto>? FailedSteps,
    SkippedDto? Skipped,
    string? WebUrl,
    string? SourceVersion = null,
    int? Changeset = null,
    // Every step that ran, only when include_steps or step_log asked for them.
    List<RunStepDto>? Steps = null);

/// <summary>
/// One failed timeline record with the stage/job it sits under, the issues Azure DevOps recorded
/// against it, and, when asked for, the tail of its log, where the error text actually is.
/// </summary>
public sealed record FailedStepDto(
    string? Stage,
    string? Job,
    string? Task,
    string? Result,
    List<string>? Errors,
    string? LogTail,
    bool? Truncated,
    LogGrepDto? LogGrep = null);

/// <summary>
/// One step of a run as it ran, in timeline order. <c>state</c> appears only while it is not
/// <c>completed</c> and <c>result</c> only when it is not <c>succeeded</c>, so a finished green
/// step is its name, its place and its duration.
/// </summary>
public sealed record RunStepDto(
    string? Stage,
    string? Job,
    string? Name,
    string? State,
    string? Result,
    int? Seconds,
    string? LogTail = null,
    bool? Truncated = null,
    LogGrepDto? LogGrep = null);

/// <summary>
/// The lines of a log matching <c>log_grep</c>, each prefixed with its 1-based line number.
/// <c>matches</c> counts every matching line; <c>hasMore</c> says the list stopped short of it.
/// </summary>
public sealed record LogGrepDto(int TotalLines, int Matches, List<string> Lines, bool? HasMore);

/// <summary>
/// A failed step paired with its timeline record's log url, so fetching the log needs no
/// re-matching by task name (not unique across jobs). Internal: the url is an API address.
/// </summary>
internal sealed record FailedStep(FailedStepDto Step, string? LogUrl);

/// <summary>
/// A listed run step with its record id, which <c>step_log</c> accepts, and its log url. Internal
/// for the same reason as <see cref="FailedStep"/>.
/// </summary>
internal sealed record RunStepEntry(RunStepDto Step, string? Id, string? LogUrl);

/// <summary>
/// A listed release task paired with its log url. Internal for the same reason as
/// <see cref="FailedStep"/>: the url is an API address.
/// </summary>
internal sealed record ReleaseTaskEntry(ReleaseTaskDto Task, string? LogUrl);

// ------------------------------------------------------- classic release pipelines
//
// Named as the API and the deployment map name them: a *release definition* is the classic
// pipeline, a *release* is one instance of it, and its stages are *environments*. The build/YAML
// tools own the word "pipeline" here and never mean a classic one. ServerInstructions spells
// that distinction out for the model.

public sealed record ReleaseDefinitionDto(
    int Id, string? Name, string? Folder, List<string>? Environments);

public sealed record ReleaseDto(
    int Id,
    string? Name,
    string? Status,
    DateTimeOffset? Created,
    string? CreatedBy,
    string? Reason,
    List<ReleaseEnvironmentDto>? Environments);

public sealed record ReleaseEnvironmentDto(int Id, string? Name, string? Status);

/// <summary>Envelope for release listings, shaped like <see cref="PipelineRunsResult"/>.</summary>
public sealed record ReleasesResult(List<ReleaseDto> Releases, bool? HasMore);

/// <summary>
/// One release read whole: what it shipped (the artifacts), and per stage where it stands, what
/// is waiting on a human, and what failed.
/// </summary>
public sealed record ReleaseDetailDto(
    int Id,
    string? Name,
    string? Definition,
    string? Status,
    DateTimeOffset? Created,
    string? CreatedBy,
    string? Reason,
    string? Description,
    List<ReleaseArtifactDto>? Artifacts,
    List<ReleaseEnvironmentDetailDto> Environments,
    SkippedDto? Skipped,
    string? WebUrl);

/// <summary>
/// What a release carries. For the usual Build artifact, <c>version</c> is the build number and
/// <c>buildId</c> is the run id, which is what get_pipeline_run takes.
///
/// <c>sourceVersion</c> and <c>changeset</c> say what that build was built from, and appear only
/// when the caller asked for them: they are one request per artifact, since a release records the
/// build it took and not the source that build came from.
/// </summary>
public sealed record ReleaseArtifactDto(
    string? Alias, string? Type, string? Definition, string? Version, int? BuildId, bool? Primary,
    string? SourceVersion = null, int? Changeset = null);

/// <summary>
/// One stage of a release. <c>pendingApprovals</c> is why a stage can sit at <c>queued</c>
/// indefinitely with nothing wrong; each entry carries the id <c>approve_release</c> takes.
/// </summary>
public sealed record ReleaseEnvironmentDetailDto(
    int Id,
    string? Name,
    string? Status,
    string? OperationStatus,
    int? Attempt,
    DateTimeOffset? Started,
    DateTimeOffset? Finished,
    string? RequestedFor,
    List<PendingApprovalDto>? PendingApprovals,
    List<FailedStepDto>? FailedSteps,
    // Every task of the latest attempt, only when include_tasks asked for them. Otherwise a
    // succeeded stage says nothing about what it ran beyond the `skipped.succeeded` count.
    List<ReleaseTaskDto>? Tasks,
    // One row per deployment job, which in a deployment-group phase is one per machine. Always
    // when there is more than one; a single job only with include_tasks, since it repeats the stage.
    List<ReleaseJobDto>? Jobs = null);

/// <summary>
/// One deployment job of a stage's latest attempt: where it ran (<c>agent</c>, the machine in a
/// deployment-group phase) and how it went. <c>status</c> is omitted when it succeeded.
/// </summary>
public sealed record ReleaseJobDto(
    string? Phase, string? Name, string? Agent, string? Status, DateTimeOffset? Started, DateTimeOffset? Finished);

public sealed record PendingApprovalDto(int Id, string? Type, string? Approver, DateTimeOffset? Created);

/// <summary>
/// One task as it ran. <c>id</c> is what <c>task_log</c> takes: unique within a deployment
/// attempt but repeated across stages, so that argument also accepts "stage / id" and lists the
/// candidates on ambiguity. A substitution task's log is often the most direct statement of what
/// value a deploy wrote, and the failure path never reaches it.
/// </summary>
public sealed record ReleaseTaskDto(
    int Id,
    string? Phase,
    string? Job,
    // The machine the task ran on, so a failure on one machine of several names it.
    string? Agent,
    string? Name,
    string? Status,
    DateTimeOffset? Started,
    DateTimeOffset? Finished,
    string? LogTail,
    bool? Truncated);

/// <summary>
/// Shaped like the other waiters: the release as <c>get_release</c> reports it, <c>environment</c>
/// naming the stage waited on, and <c>timedOut</c> only when the wait gave up.
/// </summary>
public sealed record ReleaseWaitResult(
    ReleaseDetailDto Release,
    string Environment,
    int WaitedSeconds,
    bool? TimedOut);

/// <summary>
/// What <c>approve_release</c> did, with the release afterwards so the caller can see whether the
/// deployment it unblocked has started.
/// </summary>
public sealed record ReleaseApprovalResult(ApprovalDto Approval, ReleaseDetailDto Release);

public sealed record ApprovalDto(
    int Id,
    string? Status,
    string? Type,
    string? Environment,
    string? ApprovedBy,
    string? Comments,
    DateTimeOffset? Modified);

// ------------------------------------------------- what a release definition is configured to do
//
// The tools above say what a release did; these say what it was set up to do, which is what
// answers "would editing this file change what deploys". A substitution task carries its target
// files in its own inputs, so a variable list alone cannot settle it.
//
// A secret's value never appears here: `isSecret: true` with no `value` is the whole answer. Same
// rule in the passthrough tool (see Secrets.Mask).

public sealed record ReleaseVariableDto(string Name, string? Value, bool? IsSecret, bool? AllowOverride);

/// <summary>A referenced variable group: what it is, never what is in it.</summary>
public sealed record VariableGroupDto(int Id, string? Name);

/// <summary>
/// One configured task. <c>inputs</c> is the field that matters: a File Transform, Replace Tokens
/// or JSON substitution task names its target files there. Empty inputs are dropped, since a
/// task's schema contributes dozens of them.
/// </summary>
public sealed record ReleaseTaskConfigDto(
    string? Name,
    string? Version,
    // Only when the task is switched off; enabled is the normal case.
    bool? Disabled,
    string? Condition,
    Dictionary<string, string>? Inputs);

/// <summary>
/// Where a phase is set to run. A deployment-group phase carries either <c>tags</c> or
/// <c>allMachines</c>, which spells out the empty tag list: no tags means every machine in the
/// group, including ones added later. <c>healthOption</c>, <c>timeoutMinutes</c> and
/// <c>condition</c> appear only when they differ from the designer's defaults: one target at a
/// time, no timeout, <c>succeeded()</c>.
/// </summary>
public sealed record DeployTargetConfigDto(
    DeploymentGroupRefDto? DeploymentGroup,
    // The agent queue an agentBasedDeployment phase runs on, which is not a deployment group.
    int? AgentQueue,
    List<string>? Tags,
    bool? AllMachines,
    string? HealthOption,
    int? HealthPercent,
    int? TimeoutMinutes,
    string? Condition);

/// <summary>A deployment group by id and name; get_release_definition_targets resolves the machines.</summary>
public sealed record DeploymentGroupRefDto(int Id, string? Name);

public sealed record ReleaseDeployPhaseDto(
    string? Name, string? Type, DeployTargetConfigDto? Target, List<ReleaseTaskConfigDto>? Tasks);

// ------------------------------------------------------------- deployment groups and targets
//
// Where a classic release stage lands. A deployment group is a set of machines; a stage's deploy
// phase names one and picks machines in it by tag. Both are Azure DevOps' own data, not
// organization-specific knowledge, so none of this touches the deployment map. Agent capabilities
// are never returned (the wire models above say why); the escape hatch covers the rare case.

/// <summary>
/// One machine in a deployment group. <c>status</c> appears only when the agent is not online and
/// <c>disabled</c> only when it is switched off; online and enabled is the normal state.
/// </summary>
public sealed record DeploymentMachineDto(
    int Id,
    string? Name,
    string? Status,
    bool? Disabled,
    string? AgentVersion,
    string? Os,
    List<string>? Tags);

/// <summary>
/// A deployment group. <c>machines</c> is absent when the caller did not ask for them or the group
/// has none. <c>machineCount</c> is the service's own count and always present, so a target list
/// can be compared with the whole group.
/// </summary>
public sealed record DeploymentGroupDto(
    int Id,
    string? Name,
    string? Description,
    int? MachineCount,
    List<DeploymentMachineDto>? Machines);

/// <summary>
/// One deploy phase resolved to the machines it would run on now. <c>machines</c> is an empty
/// list when the phase's tags match nothing in its group, which is itself the answer. It is absent
/// when the phase does not run on a deployment group (<c>type</c> says what it runs on) or the
/// group could not be read (<c>error</c> says why).
/// </summary>
public sealed record PhaseTargetsDto(
    string? Phase,
    string? Type,
    DeploymentGroupDto? DeploymentGroup,
    int? AgentQueue,
    List<string>? Tags,
    bool? AllMachines,
    List<DeploymentMachineDto>? Machines,
    string? Error);

public sealed record StageTargetsDto(int Id, string? Name, List<PhaseTargetsDto> Phases);

public sealed record ReleaseTargetsDto(
    int Id, string? Name, List<StageTargetsDto> Environments, string? WebUrl);

/// <summary>
/// One stage of a definition. <c>phases</c> is absent both when the caller asked for no tasks and
/// when the stage runs none; the tool's own description says which.
/// </summary>
public sealed record ReleaseDefinitionEnvironmentConfigDto(
    int Id,
    string? Name,
    List<ReleaseVariableDto>? Variables,
    List<VariableGroupDto>? VariableGroups,
    List<ReleaseDeployPhaseDto>? Phases);

public sealed record ReleaseDefinitionDetailDto(
    int Id,
    string? Name,
    string? Folder,
    string? Description,
    List<ReleaseVariableDto>? Variables,
    List<VariableGroupDto>? VariableGroups,
    List<ReleaseArtifactDto>? Artifacts,
    List<ReleaseDefinitionEnvironmentConfigDto> Environments,
    string? WebUrl);

/// <summary>
/// One place a pattern matched across the project's release definitions. <c>environment</c> is
/// absent when the match is at definition scope, <c>task</c> when it is a variable rather than a
/// task input, and <c>value</c> when the variable is a secret.
/// </summary>
public sealed record ReleaseDefinitionMatchDto(
    int DefinitionId,
    string? Definition,
    string? Environment,
    string Kind,
    string? Task,
    string Key,
    string? Value,
    bool? IsSecret,
    string MatchedIn);

/// <summary>
/// <c>scanned</c> is how many definitions were read, so an empty result means something. A capped
/// scan sets <c>hasMore</c> rather than passing itself off as complete.
/// </summary>
public sealed record ReleaseDefinitionSearchResult(
    List<ReleaseDefinitionMatchDto> Results, int Scanned, bool? HasMore);

/// <summary>
/// A build definition as configuration. <c>draftOf</c> names the definition this one is a draft
/// of. <c>mappings</c> is the TFVC workspace, <c>cloaked</c> set on the paths it excludes.
/// <c>yamlFile</c> replaces <c>phases</c> on a YAML definition, whose steps are in the file.
/// </summary>
public sealed record BuildDefinitionDetailDto(
    int Id,
    string? Name,
    string? Folder,
    int? Revision,
    int? DraftOf,
    string? Queue,
    string? Pool,
    string? RepositoryType,
    List<TfvcMappingDto>? Mappings,
    List<BuildTriggerDto>? Triggers,
    List<ReleaseVariableDto>? Variables,
    List<VariableGroupDto>? VariableGroups,
    string? YamlFile,
    List<BuildPhaseConfigDto>? Phases,
    string? WebUrl);

public sealed record TfvcMappingDto(string ServerPath, bool? Cloaked);

/// <summary><c>paths</c> keep the service's own +/- include and exclude prefixes.</summary>
public sealed record BuildTriggerDto(
    string? Type, List<string>? Branches, List<string>? Paths, bool? Batch,
    List<BuildScheduleDto>? Schedules);

/// <summary><c>days</c> is the service's own value: a day list or its flags number.</summary>
public sealed record BuildScheduleDto(string? Days, string At, string? TimeZone, List<string>? Branches);

public sealed record BuildPhaseConfigDto(string? Name, string? Condition, List<BuildStepConfigDto> Steps);

/// <summary>
/// One configured step. <c>task</c> is the task's name and version spec (<c>Npm@1.*</c>), or its
/// id when the catalog did not name it. Empty inputs are dropped, as for a release task.
/// </summary>
public sealed record BuildStepConfigDto(
    string? Name, string? Task, bool? Disabled, string? Condition, Dictionary<string, string>? Inputs);

/// <summary>
/// One place a pattern matched across the project's build definitions. <c>kind</c> is variable,
/// taskInput, mapping (key map or cloak, value the server path) or task (value the task and its
/// id). <c>phase</c> and <c>step</c> are set for the two step kinds.
/// </summary>
public sealed record BuildDefinitionMatchDto(
    int DefinitionId,
    string? Definition,
    string Kind,
    string? Phase,
    string? Step,
    string Key,
    string? Value,
    bool? IsSecret,
    string MatchedIn);

public sealed record BuildDefinitionSearchResult(
    List<BuildDefinitionMatchDto> Results, int Scanned, bool? HasMore);

/// <summary>
/// A raw REST response. <c>json</c> carries the parsed body when it is JSON and fits the cap;
/// otherwise <c>text</c> carries it and <c>truncated</c> says so. The way out is a narrower
/// `filter` or the endpoint's own paging, not a bigger cap.
///
/// <c>filterMatched</c> and <c>responseShape</c> appear together, and only when a `filter` ran and
/// matched nothing. A projection that misses returns the same empty <c>json</c> as a genuinely
/// empty resource, so without these two "your expression is wrong" and "there is nothing there"
/// are the same answer.
///
/// <c>note</c> names a typed tool that already answers this path, on the paths where one does.
/// </summary>
public sealed record ApiResponseDto(
    int Status,
    string Url,
    string? ContentType,
    JsonElement? Json,
    string? Text,
    bool? Truncated,
    bool? FilterMatched = null,
    string? ResponseShape = null,
    string? Note = null);

/// <summary>
/// Which credential this server is using and whether it still works. A dead sign-in is reported
/// as data rather than thrown: it is the answer this tool exists to give.
/// </summary>
public sealed record AuthStatusDto(
    bool SignedIn,
    string Credential,
    string? Account,
    string? Identity,
    string? TenantId,
    string? ClientId,
    string? Authority,
    DateTimeOffset? SignedInOn,
    DateTimeOffset? TokenExpires,
    int? TokenExpiresInMinutes,
    string? Organization,
    string? Project,
    string? Error,
    PatStatusDto? Pat);

/// <summary>
/// AZURE_DEVOPS_PAT, probed separately because sessions reach for it as a fallback when a tool
/// fails and need one line telling them it is dead. Absent when the variable is unset.
/// </summary>
public sealed record PatStatusDto(bool Valid, string? Identity, string? Error);

// Search envelopes always carry `total`, the service's overall match count, so an empty result
// list still says whether nothing matched (0) or the caller's limit cut it short (with hasMore).
// Snippets are the matched text with the highlight markers stripped.

public sealed record CodeSearchResult(List<CodeSearchHitDto> Results, int Total, bool? HasMore);

/// <summary>One matching file: how many places matched in it, and up to three matched snippets.</summary>
public sealed record CodeSearchHitDto(
    string? Path,
    string? Repo,
    string? Branch,
    int? Matches,
    string? Snippet,
    bool? Truncated,
    string? WebUrl);

public sealed record WorkItemSearchResult(List<WorkItemSearchHitDto> Results, int Total, bool? HasMore);

public sealed record WorkItemSearchHitDto(
    int? Id,
    string? Type,
    string? Title,
    string? State,
    string? AssignedTo,
    DateTimeOffset? Changed,
    List<string>? Tags,
    string? Snippet,
    bool? Truncated);

public sealed record WikiSearchResult(List<WikiSearchHitDto> Results, int Total, bool? HasMore);

public sealed record WikiSearchHitDto(
    string? Path,
    string? Wiki,
    string? Snippet,
    bool? Truncated,
    string? WebUrl);

/// <summary>
/// What `add_pull_request_comment` created, echoed back so a follow-up reply can be addressed at
/// the thread without a second call.
/// </summary>
public sealed record PullRequestCommentResult(int PullRequestId, int ThreadId, CommentDto Comment, string? WebUrl);

/// <summary>Envelope for the deployment map: one status per configured deployable.</summary>
public sealed record DeploymentStatusResult(List<DeployableStatusDto> Deployables);

/// <summary>
/// One deployable's production state: what is out (the release for a classic deployable, the run
/// for a pipeline one), the build it shipped, the version that build was made from (a TFVC
/// <c>changeset</c> or a git <c>commit</c>, whichever the build's repository implies), and what
/// has landed since: changesets under the deployable's paths, or commits on its branch.
/// <c>containsChangeset</c>/<c>affects</c> appear only when the caller asked about a specific
/// changeset, and only for a TFVC-built deployable. A deployable that could not be evaluated
/// reports <c>error</c> instead of failing the whole call.
/// </summary>
public sealed record DeployableStatusDto(
    string Name,
    string? Note,
    string? ReleaseDefinition,
    string? Environment,
    string? Pipeline,
    string? Release,
    DateTimeOffset? Deployed,
    string? Build,
    int? Changeset,
    string? Commit,
    string? Branch,
    string? Repository,
    List<string>? Paths,
    int? UndeployedCount,
    List<ChangesetDto>? Undeployed,
    List<CommitDto>? UndeployedCommits,
    bool? HasMore,
    bool? ContainsChangeset,
    bool? Affects,
    string? Error,
    string? WebUrl);

public sealed record ChangesetDto(int Id, string? Author, DateTimeOffset? Created, string? Comment);

// ------------------------------------------------------- TFVC

/// <summary>
/// One changeset with what it touched. <c>hasMore</c> says <c>changes</c> was cut at
/// <c>max_changes</c>; <c>commentTruncated</c> says the service cut the comment, which a listing
/// does and a read by id does not.
/// </summary>
public sealed record ChangesetDetailDto(
    int Id, string? Author, DateTimeOffset? Created, string? Comment, bool? CommentTruncated,
    List<TfvcChangeDto>? Changes, bool? HasMore, List<TfvcWorkItemDto>? WorkItems);

/// <summary><c>source</c> is where a branched, merged or renamed item came from.</summary>
public sealed record TfvcChangeDto(string Path, string? ChangeType, string? Source);

public sealed record TfvcWorkItemDto(int Id, string? Title, string? Type, string? State);

/// <summary>
/// Changesets from get_changesets (with <c>notFound</c> for ids that do not exist) or
/// list_changesets (with <c>hasMore</c> when the limit was reached).
/// </summary>
public sealed record ChangesetsResult(List<ChangesetDetailDto> Changesets, List<int>? NotFound, bool? HasMore);

/// <summary>
/// A file's text at a version, windowed by line: <c>startLine</c> is the first line returned and
/// <c>truncated</c> says lines exist outside the window. A folder instead returns its immediate
/// <c>children</c>.
/// </summary>
public sealed record TfvcFileDto(
    string Path, int? Version, string? Content, int? StartLine, int? TotalLines, bool? Truncated,
    List<TfvcEntryDto>? Children, bool? HasMore);

public sealed record TfvcEntryDto(string Path, bool? IsFolder);

public sealed record ShelvesetDto(
    string? Name, string? Owner, DateTimeOffset? Created, string? Comment,
    List<TfvcWorkItemDto>? WorkItems, List<TfvcChangeDto>? Changes, bool? HasMore);

public sealed record CommitDto(string Id, string? Author, DateTimeOffset? Date, string? Comment);

/// <summary>
/// What was filtered out, so "nothing there" is distinguishable from "everything was filtered".
/// Each count is null when it did not fire. <c>fields</c> and <c>updates</c> belong to work item
/// history: bookkeeping fields that change on every update, and updates that held nothing else.
/// </summary>
public sealed record SkippedDto(int? Deleted, int? System, int? Succeeded, int? Fields = null, int? Updates = null);

internal sealed class SkipCounter
{
    public int Deleted;
    public int System;
    public int Succeeded;
    public int Fields;
    public int Updates;

    public SkippedDto? ToDto() => Deleted == 0 && System == 0 && Succeeded == 0 && Fields == 0 && Updates == 0
        ? null
        : new SkippedDto(
            Deleted == 0 ? null : Deleted,
            System == 0 ? null : System,
            Succeeded == 0 ? null : Succeeded,
            Fields == 0 ? null : Fields,
            Updates == 0 ? null : Updates);
}

// -------------------------------------------------------------------------- mapping

/// <summary>
/// Wire shape to output shape. Pure and static, so tests reach all of it without an Azure DevOps
/// organization behind it.
/// </summary>
internal static class Mapping
{
    /// <summary>
    /// Whether a build's <c>status</c> means it has stopped moving. Verdict is in <c>result</c>
    /// and progress in <c>status</c>, and only <c>completed</c> is an end state. <c>cancelling</c>
    /// is not: it becomes <c>completed</c> once the cancellation lands, so a waiter treating it as
    /// terminal would report a run still winding down. An absent status counts as terminal.
    /// </summary>
    internal static bool IsTerminalRunStatus(string? status) =>
        status is null || status.Equals("completed", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a pull request's <c>status</c> means it has stopped moving. <c>active</c> is the
    /// only state a pull request leaves on its own; <c>completed</c> and <c>abandoned</c> are both
    /// ends and the DTO's status says which. Anything unrecognized or absent counts as terminal,
    /// so a waiter returns what it sees instead of polling an unknown state until the timeout.
    /// </summary>
    internal static bool IsTerminalPullRequestStatus(string? status) =>
        !string.Equals(status, "active", StringComparison.OrdinalIgnoreCase);

    /// <summary>Fields worth asking for in list results. Anything else is padding.</summary>
    internal static readonly string[] ListFields =
    [
        "System.TeamProject", "System.WorkItemType", "System.Title", "System.State",
        "System.AssignedTo", "System.ChangedDate", "System.AreaPath", "System.IterationPath",
        "System.Tags", "Microsoft.VSTS.Common.Priority",
    ];

    internal static ProjectDto Project(WireProject p) => new(
        p.Id,
        p.Name,
        TrimDescription(p.Description, p.Name),
        // "wellFormed" is the state of every project anyone can use.
        string.Equals(p.State, "wellFormed", StringComparison.OrdinalIgnoreCase) ? null : p.State,
        string.Equals(p.Visibility, "private", StringComparison.OrdinalIgnoreCase) ? null : p.Visibility);

    internal static RepoDto Repo(WireRepo r) => new(
        r.Id, r.Name, ShortBranch(r.DefaultBranch), r.IsDisabled is true ? true : null);

    internal static PullRequestDto PullRequest(WirePullRequest pr, bool includeRepo) => new(
        pr.PullRequestId,
        pr.Title,
        pr.Status,
        includeRepo ? pr.Repository?.Name : null,
        pr.CreatedBy?.DisplayName,
        pr.CreationDate,
        ShortBranch(pr.SourceRefName),
        ShortBranch(pr.TargetRefName),
        pr.IsDraft is true ? true : null,
        // "succeeded" says nothing; every other merge status is a reason a PR is stuck.
        string.Equals(pr.MergeStatus, "succeeded", StringComparison.OrdinalIgnoreCase) ? null : pr.MergeStatus,
        Reviewers(pr.Reviewers));

    internal static List<ReviewerDto>? Reviewers(List<WireReviewer>? reviewers)
    {
        var mapped = (reviewers ?? [])
            .Where(r => r.DisplayName is not null)
            .Select(r => new ReviewerDto(r.DisplayName, Vote(r.Vote), r.IsRequired is true ? true : null))
            .ToList();
        return mapped.Count > 0 ? mapped : null;
    }

    /// <summary>The vote scale is documented as -10..10. No vote is the default and says nothing.</summary>
    internal static string? Vote(int? vote) => vote switch
    {
        10 => "approved",
        5 => "approved with suggestions",
        -5 => "waiting for author",
        -10 => "rejected",
        _ => null,
    };

    /// <summary>
    /// A pull request thread, or null when nothing survives filtering. Deleted comments and the
    /// system threads posted for every push, vote and policy evaluation are counted, not dropped.
    /// </summary>
    internal static ThreadDto? Thread(WireThread t, bool includeSystem, int bodyLimit, SkipCounter counts)
    {
        if (t.IsDeleted is true)
        {
            counts.Deleted++;
            return null;
        }

        var comments = new List<CommentDto>();
        foreach (var c in t.Comments ?? [])
        {
            if (c.IsDeleted is true)
            {
                counts.Deleted++;
                continue;
            }
            var isSystem = c.CommentType is not null &&
                           !string.Equals(c.CommentType, "text", StringComparison.OrdinalIgnoreCase);
            if (isSystem && !includeSystem)
            {
                counts.System++;
                continue;
            }
            var (body, truncated) = Text.Truncate(Text.FromMarkdown(c.Content), bodyLimit);
            comments.Add(new CommentDto(
                c.Id,
                c.Author?.DisplayName,
                c.PublishedDate,
                isSystem ? c.CommentType : null, // omit the redundant default "text"
                body,
                truncated));
        }

        if (comments.Count == 0)
        {
            return null; // an all-system thread: already counted, nothing left to show
        }

        return new ThreadDto(
            t.Id,
            t.Status,
            t.ThreadContext?.FilePath,
            t.ThreadContext?.RightFileStart?.Line ?? t.ThreadContext?.LeftFileStart?.Line,
            comments);
    }

    internal static CommentDto? WorkItemComment(WireWorkItemComment c, int bodyLimit, SkipCounter counts)
    {
        if (c.IsDeleted is true)
        {
            counts.Deleted++;
            return null;
        }
        var (body, truncated) = Text.Truncate(Text.FromHtml(c.Text), bodyLimit);
        return new CommentDto(c.Id, c.CreatedBy?.DisplayName, c.CreatedDate, null, body, truncated);
    }

    internal static WorkItemDto WorkItem(WireWorkItem w)
    {
        var project = Str(w.Fields, "System.TeamProject");
        return new WorkItemDto(
            w.Id,
            Str(w.Fields, "System.WorkItemType"),
            Str(w.Fields, "System.Title"),
            Str(w.Fields, "System.State"),
            Person(w.Fields, "System.AssignedTo"),
            Date(w.Fields, "System.ChangedDate"),
            TrimPath(Str(w.Fields, "System.AreaPath"), project),
            TrimPath(Str(w.Fields, "System.IterationPath"), project),
            Tags(Str(w.Fields, "System.Tags")),
            Int(w.Fields, "Microsoft.VSTS.Common.Priority"));
    }

    /// <summary>
    /// The fields a detail read needs on top of <see cref="ListFields"/>: the three bodies, plus the
    /// identity and sizing fields the typed shape carries. A batched read has to name its fields
    /// up front, where a single read gets them all through <c>$expand</c>.
    /// </summary>
    internal static readonly string[] DetailFields =
    [
        .. ListFields,
        "System.Reason", "System.CreatedBy", "System.CreatedDate", "System.Description",
        "Microsoft.VSTS.TCM.ReproSteps", "Microsoft.VSTS.Common.AcceptanceCriteria",
        "Microsoft.VSTS.Scheduling.OriginalEstimate", "Microsoft.VSTS.Scheduling.RemainingWork",
        "Microsoft.VSTS.Scheduling.CompletedWork", "Microsoft.VSTS.Scheduling.StoryPoints",
        "Microsoft.VSTS.Scheduling.Effort",
    ];

    /// <summary>
    /// The requested fields as the caller named them, flattened to strings: an identity becomes its
    /// display name, everything else its own text, since a named field is asked for by value and
    /// not for the service's envelope around it. A field the item does not carry is left out rather
    /// than emitted empty. Names match case-insensitively: the service accepts any casing in the
    /// request but answers with canonical names, so an exact-case lookup would drop a field the
    /// service returned.
    /// </summary>
    internal static Dictionary<string, string>? Projected(
        Dictionary<string, JsonElement>? fields, IReadOnlyList<string> requested)
    {
        if (fields is null || requested.Count == 0)
        {
            return null;
        }
        var picked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in requested)
        {
            if (!fields.TryGetValue(name, out var value))
            {
                var hit = fields.FirstOrDefault(
                    kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase));
                if (hit.Key is null)
                {
                    continue;
                }
                value = hit.Value;
            }
            var text = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Object =>
                    value.TryGetProperty("displayName", out var dn) && dn.ValueKind == JsonValueKind.String
                        ? dn.GetString()
                        : value.ToString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => value.ToString(),
            };
            if (text is { Length: > 0 })
            {
                picked[name] = text;
            }
        }
        return picked.Count > 0 ? picked : null;
    }

    /// <summary>
    /// What a write echoes back: enough to recognize the item, plus the fields the write actually
    /// set, read back from the service's own response so the values are what landed and not what
    /// was sent. Returning the whole item after a one-field update spends the size of a read on
    /// confirming a write. Relations ride along when the wire carries them — the response has them
    /// only when the patch asked (<c>$expand=relations</c>, the reparent case), and a parent change
    /// cannot be confirmed without them.
    /// </summary>
    internal static WorkItemDetailDto WorkItemWritten(
        WireWorkItem w, IReadOnlyList<string> written, string orgUrl) =>
        BareDetail(w.Id) with
        {
            Type = Str(w.Fields, "System.WorkItemType"),
            Title = Str(w.Fields, "System.Title"),
            State = Str(w.Fields, "System.State"),
            WebUrl = WorkItemUrl(orgUrl, Str(w.Fields, "System.TeamProject"), w.Id),
            Fields = Projected(w.Fields, written),
            Relations = Relations(w.Relations),
        };

    /// <inheritdoc cref="WorkItemFields"/>
    internal static WorkItemDto WorkItemRowFields(WireWorkItem w, IReadOnlyList<string> requested) =>
        BareRow(w.Id) with { Fields = Projected(w.Fields, requested) };

    /// <summary>
    /// An item as nothing but the fields that were asked for. The typed properties stay null and
    /// so serialize away, which is the point: a caller naming its own fields wants those and not a
    /// shape built around different ones.
    /// </summary>
    internal static WorkItemDetailDto WorkItemFields(WireWorkItem w, IReadOnlyList<string> requested) =>
        BareDetail(w.Id) with { Fields = Projected(w.Fields, requested) };

    // The two shapes below let the partial mappers name what they set. Every property but the id
    // is null, so argument order carries no meaning and a field added or moved in the record
    // cannot land in the wrong one — which a run of positional nulls invites, all of these being
    // nullable and so no compiler error.

    /// <summary>A detail shape carrying nothing but the id, to be filled in by name.</summary>
    private static WorkItemDetailDto BareDetail(int id) =>
        new(id, null, null, null, null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null);

    /// <summary>A query row carrying nothing but the id, to be filled in by name.</summary>
    private static WorkItemDto BareRow(int id) =>
        new(id, null, null, null, null, null, null, null, null, null);

    internal static WorkItemDetailDto WorkItemDetail(
        WireWorkItem w, int bodyLimit, string orgUrl, List<CommentDto>? comments, SkippedDto? skipped)
    {
        var project = Str(w.Fields, "System.TeamProject");
        var (description, dTrunc) = Text.Truncate(Text.FromHtml(Str(w.Fields, "System.Description")), bodyLimit);
        var (repro, rTrunc) = Text.Truncate(
            Text.FromHtml(Str(w.Fields, "Microsoft.VSTS.TCM.ReproSteps")), bodyLimit);
        var (criteria, cTrunc) = Text.Truncate(
            Text.FromHtml(Str(w.Fields, "Microsoft.VSTS.Common.AcceptanceCriteria")), bodyLimit);

        return new WorkItemDetailDto(
            w.Id,
            Str(w.Fields, "System.WorkItemType"),
            Str(w.Fields, "System.Title"),
            Str(w.Fields, "System.State"),
            // Reason repeats the state often enough ("New"/"New", "Done"/"Completed") to be noise.
            TrimDescription(Str(w.Fields, "System.Reason"), Str(w.Fields, "System.State")),
            Person(w.Fields, "System.AssignedTo"),
            Person(w.Fields, "System.CreatedBy"),
            Date(w.Fields, "System.CreatedDate"),
            Date(w.Fields, "System.ChangedDate"),
            TrimPath(Str(w.Fields, "System.AreaPath"), project),
            TrimPath(Str(w.Fields, "System.IterationPath"), project),
            Tags(Str(w.Fields, "System.Tags")),
            Int(w.Fields, "Microsoft.VSTS.Common.Priority"),
            Number(w.Fields, "Microsoft.VSTS.Scheduling.OriginalEstimate"),
            Number(w.Fields, "Microsoft.VSTS.Scheduling.RemainingWork"),
            Number(w.Fields, "Microsoft.VSTS.Scheduling.CompletedWork"),
            Number(w.Fields, "Microsoft.VSTS.Scheduling.StoryPoints"),
            Number(w.Fields, "Microsoft.VSTS.Scheduling.Effort"),
            description,
            repro,
            criteria,
            dTrunc is true || rTrunc is true || cTrunc is true ? true : null,
            Relations(w.Relations),
            comments is { Count: > 0 } ? comments : null,
            skipped,
            WorkItemUrl(orgUrl, project, w.Id));
    }

    internal static List<RelationDto>? Relations(List<WireRelation>? relations)
    {
        var mapped = (relations ?? [])
            .Where(r => r.Rel is not null)
            .Select(r => new RelationDto(
                ShortRelation(r.Rel),
                AttributeString(r.Attributes, "name"),
                LinkedWorkItemId(r.Url),
                // The id says everything a work item link has to say. Keep the url only when it
                // points at something else (a commit, a pull request, an attachment).
                LinkedWorkItemId(r.Url) is null ? r.Url : null))
            .ToList();
        return mapped.Count > 0 ? mapped : null;
    }

    /// <summary>
    /// Fields that change on every update, or restate the update's own author and time, so that
    /// listing them would bury what the update actually did. Counted in <c>skipped.fields</c>.
    /// </summary>
    internal static readonly HashSet<string> BookkeepingFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Id", "System.Rev", "System.Watermark", "System.ChangedDate", "System.ChangedBy",
        "System.AuthorizedDate", "System.AuthorizedAs", "System.RevisedDate", "System.PersonId",
        "System.CreatedDate", "System.CreatedBy", "System.CommentCount", "System.NodeName",
        "System.AreaId", "System.IterationId",
        "Microsoft.VSTS.Common.StateChangeDate", "Microsoft.VSTS.Common.ActivatedDate",
        "Microsoft.VSTS.Common.ActivatedBy", "Microsoft.VSTS.Common.ResolvedDate",
        "Microsoft.VSTS.Common.ResolvedBy", "Microsoft.VSTS.Common.ClosedDate",
        "Microsoft.VSTS.Common.ClosedBy",
    };

    /// <summary>Rich-text fields: reported as changed, with only the new value, cut short.</summary>
    internal static readonly HashSet<string> RichTextFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Description", "Microsoft.VSTS.TCM.ReproSteps", "Microsoft.VSTS.Common.AcceptanceCriteria",
        "Microsoft.VSTS.TCM.SystemInfo",
    };

    /// <summary>
    /// A work item's updates as changes, newest first. Bookkeeping fields are dropped and counted,
    /// and an update left with nothing is dropped and counted too. <paramref name="since"/> and
    /// <paramref name="by"/> are the caller's window, not filters, so what they exclude is not
    /// counted. <paramref name="fields"/>, when given, keeps only those fields; comments and links
    /// are kept regardless.
    /// </summary>
    internal static (List<WorkItemChangeDto> Changes, bool HasMore) WorkItemHistory(
        IReadOnlyList<WireWorkItemUpdate> updates, DateTimeOffset? since, Func<WireIdentity?, bool>? by,
        IReadOnlyCollection<string>? fields, int bodyLimit, int limit, SkipCounter counts)
    {
        var changes = new List<WorkItemChangeDto>();
        foreach (var update in updates.OrderByDescending(u => u.Rev))
        {
            var date = UpdateDate(update);
            if (date < since || (by is not null && !by(update.RevisedBy)))
            {
                continue;
            }

            var mapped = new Dictionary<string, FieldChangeDto>();
            string? comment = null;
            bool? truncated = null;
            foreach (var (name, change) in update.Fields ?? [])
            {
                if (BookkeepingFields.Contains(name) || name.StartsWith("System.AreaLevel", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("System.IterationLevel", StringComparison.OrdinalIgnoreCase))
                {
                    counts.Fields++;
                    continue;
                }
                if (name.Equals("System.History", StringComparison.OrdinalIgnoreCase))
                {
                    (comment, var cut) = Text.Truncate(Text.FromHtml(FieldText(change.NewValue)), bodyLimit);
                    truncated = cut is true ? true : truncated;
                    continue;
                }
                if (fields is { Count: > 0 } && !fields.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
                // An empty value set to another empty value (a creation's blank Tags) says nothing.
                if (FieldChange(name, change, bodyLimit) is var field && !RichTextFields.Contains(name) && field.From == field.To)
                {
                    counts.Fields++;
                    continue;
                }
                mapped[name] = field;
            }
            var linked = LinkChanges(update.Relations?.Added);
            var unlinked = LinkChanges(update.Relations?.Removed);

            if (mapped.Count == 0 && comment is null && linked is null && unlinked is null)
            {
                counts.Updates++;
                continue;
            }
            if (changes.Count >= limit)
            {
                return (changes, true);
            }
            changes.Add(new WorkItemChangeDto(
                update.Rev, update.RevisedBy?.DisplayName, date,
                mapped.Count > 0 ? mapped : null, comment, truncated, linked, unlinked));
        }
        return (changes, false);
    }

    /// <summary>
    /// When the update was made: <c>System.ChangedDate</c>'s new value, which every update carries.
    /// <c>revisedDate</c> is not it (see <see cref="WireWorkItemUpdate"/>).
    /// </summary>
    internal static DateTimeOffset? UpdateDate(WireWorkItemUpdate update) =>
        update.Fields?.GetValueOrDefault("System.ChangedDate")?.NewValue is { ValueKind: JsonValueKind.String } value &&
        value.TryGetDateTimeOffset(out var date)
            ? date
            : null;

    private static FieldChangeDto FieldChange(string name, WireFieldChange change, int bodyLimit)
    {
        if (RichTextFields.Contains(name))
        {
            var (to, cut) = Text.Truncate(Text.FromHtml(FieldText(change.NewValue)), bodyLimit);
            return new FieldChangeDto(null, to, cut);
        }
        var (from, fromCut) = Text.Truncate(FieldText(change.OldValue), bodyLimit);
        var (next, toCut) = Text.Truncate(FieldText(change.NewValue), bodyLimit);
        return new FieldChangeDto(from, next, fromCut is true || toCut is true ? true : null);
    }

    /// <summary>A field value as text: a person by display name, anything else as written.</summary>
    internal static string? FieldText(JsonElement? value) => value switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } s => s.GetString() is { Length: > 0 } text ? text : null,
        { ValueKind: JsonValueKind.Object } o => o.TryGetProperty("displayName", out var name) ? name.GetString() : o.GetRawText(),
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        { } other => other.GetRawText(),
    };

    private static List<LinkChangeDto>? LinkChanges(List<WireRelation>? relations)
    {
        var mapped = (relations ?? []).Where(r => r.Url is not null).Select(LinkChange).ToList();
        return mapped.Count > 0 ? mapped : null;
    }

    /// <summary>
    /// What a relation points at. Artifact links are vstfs urls whose last segment is the id:
    /// <c>VersionControl/Changeset/34543</c>, <c>Build/Build/18518</c>, and
    /// <c>Git/Commit/{project}%2F{repo}%2F{sha}</c>, whose id is the hash after the last %2F.
    /// </summary>
    internal static LinkChangeDto LinkChange(WireRelation relation)
    {
        var url = relation.Url!;
        var name = AttributeString(relation.Attributes, "name") ?? ShortRelation(relation.Rel);
        var last = url[(url.LastIndexOf('/') + 1)..];
        if (LinkedWorkItemId(url) is { } workItem)
        {
            return new LinkChangeDto(name, workItem, null, null, null, null);
        }
        if (url.StartsWith("vstfs:///VersionControl/Changeset/", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(last, CultureInfo.InvariantCulture, out var changeset))
        {
            return new LinkChangeDto(name, null, changeset, null, null, null);
        }
        if (url.StartsWith("vstfs:///Build/Build/", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(last, CultureInfo.InvariantCulture, out var build))
        {
            return new LinkChangeDto(name, null, null, build, null, null);
        }
        if (url.StartsWith("vstfs:///Git/Commit/", StringComparison.OrdinalIgnoreCase))
        {
            var slash = last.LastIndexOf("%2F", StringComparison.OrdinalIgnoreCase);
            return new LinkChangeDto(name, null, null, null, slash < 0 ? last : last[(slash + 3)..], null);
        }
        return new LinkChangeDto(name, null, null, null, null, url);
    }

    internal static ChangesetDto Changeset(WireTfvcChangesetRef c) =>
        new(c.ChangesetId, c.Author?.DisplayName, c.CreatedDate, c.Comment);

    /// <summary>
    /// A changeset with its changes cut at <paramref name="maxChanges"/>. The service's own
    /// <c>hasMoreChanges</c> counts as a cut too: it is set when <c>maxChangeCount</c> was reached.
    /// </summary>
    internal static ChangesetDetailDto ChangesetDetail(WireTfvcChangeset c, int maxChanges)
    {
        var (changes, cut) = TfvcChanges(c.Changes, maxChanges);
        return new ChangesetDetailDto(
            c.ChangesetId,
            c.Author?.DisplayName,
            c.CreatedDate,
            c.Comment is { Length: > 0 } comment ? comment : null,
            c.CommentTruncated is true ? true : null,
            changes,
            cut || c.HasMoreChanges is true ? true : null,
            TfvcWorkItems(c.WorkItems));
    }

    internal static ShelvesetDto Shelveset(WireShelveset s, int maxChanges)
    {
        var (changes, cut) = TfvcChanges(s.Changes, maxChanges);
        return new ShelvesetDto(
            s.Name, s.Owner?.DisplayName, s.CreatedDate, s.Comment is { Length: > 0 } c ? c : null,
            TfvcWorkItems(s.WorkItems), changes, cut ? true : null);
    }

    /// <summary>
    /// Changes cut at <paramref name="max"/>, and whether that cut anything. <c>source</c> is kept
    /// only where it differs from the path, which is a branch, merge or rename.
    /// </summary>
    internal static (List<TfvcChangeDto>? Changes, bool Cut) TfvcChanges(List<WireTfvcChange>? changes, int max)
    {
        var mapped = (changes ?? [])
            .Where(c => c.Item?.Path is not null)
            .Select(c => new TfvcChangeDto(
                c.Item!.Path!,
                c.ChangeType,
                c.SourceServerItem is { Length: > 0 } source &&
                !string.Equals(source, c.Item.Path, StringComparison.OrdinalIgnoreCase)
                    ? source
                    : null))
            .ToList();
        return mapped.Count == 0 ? (null, false) : (mapped.Take(max).ToList(), mapped.Count > max);
    }

    private static List<TfvcWorkItemDto>? TfvcWorkItems(List<WireTfvcWorkItem>? items) =>
        items is { Count: > 0 }
            ? [.. items.Select(w => new TfvcWorkItemDto(w.Id, w.Title, w.WorkItemType, w.State))]
            : null;

    internal static CommitDto Commit(WireGitCommitRef c) =>
        new(c.CommitId ?? "", c.Author?.Name, c.Author?.Date, c.Comment);

    internal static PipelineDto Pipeline(WirePipeline p) => new(
        p.Id, p.Name, string.Equals(p.Folder, "\\", StringComparison.Ordinal) ? null : p.Folder);

    internal static PipelineRunDto Run(WireBuild b) => Run(b, namePipeline: false);

    internal static PipelineRunDto Run(WireBuild b, bool namePipeline) => new(
        b.Id,
        b.BuildNumber,
        // A finished run says everything through `result`; only unfinished runs need a status.
        string.Equals(b.Status, "completed", StringComparison.OrdinalIgnoreCase) ? null : b.Status,
        b.Result,
        b.QueueTime,
        b.FinishTime,
        ShortBranch(b.SourceBranch),
        b.RequestedFor?.DisplayName,
        b.SourceVersion is { Length: > 0 } ? b.SourceVersion : null,
        Changeset(b.SourceVersion),
        namePipeline ? b.Definition?.Name : null,
        b.Reason is "individualCI" or "batchedCI" or null or "" ? null : b.Reason);

    /// <summary>
    /// A source version as a changeset number, or null in a git repository. Whether the version
    /// parses as a number is how this server already tells the two apart (see VersionStateAsync);
    /// reading the repository type instead would be a second answer to a settled question.
    /// </summary>
    internal static int? Changeset(string? sourceVersion) =>
        sourceVersion is { Length: > 0 } &&
        int.TryParse(sourceVersion, CultureInfo.InvariantCulture, out var changeset)
            ? changeset
            : null;

    /// <summary>
    /// Walks the build timeline and reports only what failed, with the stage and job it belongs to.
    /// Records that succeeded are counted into <paramref name="counts"/>; ones that never ran are
    /// neither listed nor counted. Each step carries the log url of its own record, since a task
    /// name is not unique across jobs and pairing by name could attach the wrong log.
    /// </summary>
    internal static List<FailedStep> FailedSteps(
        WireTimeline timeline, int maxErrors, SkipCounter counts, bool countSucceeded = true)
    {
        var records = timeline.Records ?? [];
        var byId = records.Where(r => r.Id is not null).ToDictionary(r => r.Id!, r => r);

        var failed = new List<FailedStep>();
        foreach (var record in records.OrderBy(r => r.Order ?? int.MaxValue))
        {
            if (!IsRunTaskFailure(record.Result))
            {
                // Not counted when include_steps lists the passing steps anyway.
                if (countSucceeded && IsRunTaskSuccess(record.Result))
                {
                    counts.Succeeded++;
                }
                continue;
            }
            // Stage and job failures roll up the task that actually failed. Listing them too
            // would report the same failure three times.
            if (!string.Equals(record.Type, "Task", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var (stage, job) = Ancestors(record, byId);
            var errors = (record.Issues ?? [])
                .Where(i => string.Equals(i.Type, "error", StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Message)
                .OfType<string>()
                .Take(maxErrors)
                .ToList();

            failed.Add(new FailedStep(
                new FailedStepDto(
                    stage, job, record.Name, record.Result, errors.Count > 0 ? errors : null, null, null),
                record.Log?.Url));
        }
        return failed;
    }

    internal static bool IsRunTaskFailure(string? result) =>
        string.Equals(result, "failed", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(result, "canceled", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(result, "abandoned", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Not the negation of <see cref="IsRunTaskFailure"/>: a skipped stage and a task that has not
    /// started are neither, and counting them as passing overstates what the run did.
    /// </summary>
    internal static bool IsRunTaskSuccess(string? result) =>
        string.Equals(result, "succeeded", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(result, "succeededWithIssues", StringComparison.OrdinalIgnoreCase);

    /// <summary>Climbs parentId to name the stage and job a task record sits under.</summary>
    private static (string? Stage, string? Job) Ancestors(
        WireTimelineRecord record, Dictionary<string, WireTimelineRecord> byId)
    {
        string? stage = null;
        string? job = null;
        var current = record;
        var depth = 0;
        while (current.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent) && depth++ < 10)
        {
            if (string.Equals(parent.Type, "Stage", StringComparison.OrdinalIgnoreCase))
            {
                stage ??= parent.Name;
            }
            else if (string.Equals(parent.Type, "Job", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(parent.Type, "Phase", StringComparison.OrdinalIgnoreCase))
            {
                job ??= parent.Name;
            }
            current = parent;
        }
        return (stage, job);
    }

    /// <summary>
    /// Every task record that ran, in the order it ran. <c>order</c> restarts under each parent
    /// (a job's first task and its stage are both 1), so the order is a depth-first walk of the
    /// record tree rather than one sort. A step that is still pending or was skipped never ran
    /// and is not listed, as in <see cref="FailedSteps"/>.
    /// </summary>
    internal static List<RunStepEntry> RunSteps(WireTimeline timeline)
    {
        var records = timeline.Records ?? [];
        var byId = records.Where(r => r.Id is not null).ToDictionary(r => r.Id!, r => r);
        var children = records.ToLookup(r => r.ParentId is { } p && byId.ContainsKey(p) ? p : "");

        var steps = new List<RunStepEntry>();
        void Walk(string parent, int depth)
        {
            foreach (var record in children[parent].OrderBy(r => r.Order ?? int.MaxValue))
            {
                if (string.Equals(record.Type, "Task", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(record.State, "pending", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(record.Result, "skipped", StringComparison.OrdinalIgnoreCase))
                    {
                        steps.Add(RunStep(record, byId));
                    }
                }
                else if (record.Id is { } id && depth < 10)
                {
                    Walk(id, depth + 1);
                }
            }
        }
        Walk("", 0);
        return steps;
    }

    private static RunStepEntry RunStep(WireTimelineRecord record, Dictionary<string, WireTimelineRecord> byId)
    {
        var (stage, job) = Ancestors(record, byId);
        return new RunStepEntry(
            new RunStepDto(
                // The stage a pipeline without stages runs in, named on every step and meaning none.
                stage == "__default" ? null : stage,
                job,
                record.Name,
                string.Equals(record.State, "completed", StringComparison.OrdinalIgnoreCase) ? null : record.State,
                string.Equals(record.Result, "succeeded", StringComparison.OrdinalIgnoreCase) ? null : record.Result,
                record is { StartTime: { } start, FinishTime: { } finish }
                    ? (int)Math.Round((finish - start).TotalSeconds)
                    : null),
            record.Id,
            record.Log?.Url);
    }

    /// <summary>
    /// The lines of <paramref name="log"/> that <paramref name="pattern"/> matches, numbered from
    /// 1, the first <paramref name="max"/> of them. A matching line longer than
    /// <see cref="GrepLineLimit"/> is cut there: one minified bundle on a line would otherwise be
    /// the whole answer.
    /// </summary>
    internal static LogGrepDto LogGrep(string log, Regex pattern, int max)
    {
        var all = log.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        var lines = new List<string>();
        var matches = 0;
        for (var i = 0; i < all.Length; i++)
        {
            if (!pattern.IsMatch(all[i]))
            {
                continue;
            }
            if (++matches <= max)
            {
                var line = all[i].Length > GrepLineLimit ? all[i][..GrepLineLimit] + "…" : all[i];
                lines.Add($"{i + 1}: {line}");
            }
        }
        return new LogGrepDto(log.Length == 0 ? 0 : all.Length, matches, lines, matches > max ? true : null);
    }

    internal const int GrepLineLimit = 500;

    /// <summary>Keeps the end of a log: a build failure is explained by its last lines.</summary>
    internal static (string? Tail, bool? Truncated) LogTail(string log, int lines)
    {
        if (lines <= 0 || string.IsNullOrWhiteSpace(log))
        {
            return (null, null);
        }
        var all = log.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        var kept = all.Length <= lines ? all : all[^lines..];
        return (string.Join("\n", kept), all.Length > lines ? true : null);
    }

    // ------------------------------------------------------- classic release pipelines

    internal static ReleaseDefinitionDto ReleaseDefinition(
        WireReleaseDefinition d) => new(
        d.Id,
        d.Name,
        // Release definitions live in folders spelled "\", the same as a pipeline's root folder.
        string.Equals(d.Path, "\\", StringComparison.Ordinal) ? null : d.Path,
        // Rank order: the order they deploy in. Names, not ids; the release tools take either.
        (d.Environments ?? []).OrderBy(e => e.Rank ?? 0).Select(e => e.Name).OfType<string>().ToList()
            is { Count: > 0 } environments ? environments : null);

    internal static ReleaseDto Release(WireRelease r) => new(
        r.Id,
        r.Name,
        // "active" is the state of every release that was not abandoned or left as a draft.
        string.Equals(r.Status, "active", StringComparison.OrdinalIgnoreCase) ? null : r.Status,
        r.CreatedOn,
        r.CreatedBy?.DisplayName,
        r.Reason,
        (r.Environments ?? []).OrderBy(e => e.Rank ?? 0)
            .Select(e => new ReleaseEnvironmentDto(e.Id, e.Name, e.Status))
            .ToList() is { Count: > 0 } environments ? environments : null);

    internal static ReleaseArtifactDto ReleaseArtifact(WireReleaseArtifact a)
    {
        var version = a.DefinitionReference?.Version;
        return new ReleaseArtifactDto(
            a.Alias,
            a.Type,
            a.DefinitionReference?.Definition?.Name,
            version?.Name,
            // The version id of a Build artifact is the build/run id, as a string on the wire.
            string.Equals(a.Type, "Build", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(version?.Id, CultureInfo.InvariantCulture, out var buildId) ? buildId : null,
            a.IsPrimary is true ? true : null);
    }

    /// <summary>
    /// The highest-numbered attempt. A redeploy adds an attempt instead of replacing the last,
    /// so the first entry can be a failure that was later retried successfully.
    /// </summary>
    internal static WireDeploymentAttempt? LatestAttempt(WireReleaseEnvironment env) =>
        (env.DeploySteps ?? []).OrderByDescending(d => d.Attempt).FirstOrDefault();

    /// <summary>
    /// Why a stage failed: the failed tasks of its latest attempt, with the phase and job they sit
    /// under. Tasks that passed are counted rather than listed, as <see cref="FailedSteps"/> does;
    /// tasks that never ran are neither. Tasks need <c>$expand=tasks</c> on the read.
    /// </summary>
    internal static List<FailedStep> ReleaseFailedSteps(
        WireReleaseEnvironment env, int maxErrors, SkipCounter counts, bool countSucceeded = true)
    {
        var failed = new List<FailedStep>();
        if (LatestAttempt(env) is not { } attempt)
        {
            return failed;
        }
        foreach (var phase in (attempt.ReleaseDeployPhases ?? []).OrderBy(p => p.Rank ?? 0))
        {
            foreach (var job in phase.DeploymentJobs ?? [])
            {
                foreach (var task in (job.Tasks ?? []).OrderBy(t => t.Rank ?? 0))
                {
                    if (!IsReleaseTaskFailure(task.Status))
                    {
                        // Not counted when include_tasks lists the passing tasks anyway:
                        // `skipped.succeeded` must not claim they were filtered out.
                        if (countSucceeded && IsReleaseTaskSuccess(task.Status))
                        {
                            counts.Succeeded++;
                        }
                        continue;
                    }
                    var errors = (task.Issues ?? [])
                        .Where(i => string.Equals(i.IssueType, "error", StringComparison.OrdinalIgnoreCase))
                        .Select(i => i.Message)
                        .OfType<string>()
                        .Take(maxErrors)
                        .ToList();
                    failed.Add(new FailedStep(
                        new FailedStepDto(
                            phase.Name, job.Job?.Name, task.Name, task.Status,
                            errors.Count > 0 ? errors : null, null, null),
                        task.LogUrl));
                }
            }
        }
        return failed;
    }

    /// <summary>
    /// Release Management reports a task's verdict under two spellings apiece, <c>failed</c> and
    /// <c>failure</c>, <c>succeeded</c> and <c>success</c>, both in its own enum. Matching only
    /// the familiar one silently drops half the failures.
    /// </summary>
    internal static bool IsReleaseTaskFailure(string? status) =>
        status is not null &&
        (status.Equals("failed", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("failure", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("canceled", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Not the negation of <see cref="IsReleaseTaskFailure"/>: skipped and pending tasks are
    /// neither, and counting them as passing overstates what the deployment did.
    /// <c>partiallySucceeded</c> is the release side's <c>succeededWithIssues</c>.
    /// </summary>
    internal static bool IsReleaseTaskSuccess(string? status) =>
        status is not null &&
        (status.Equals("succeeded", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("success", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("partiallySucceeded", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The approvals a stage is actually waiting on: pending, minus the automated placeholders
    /// Azure DevOps records for stages that need no approval.
    /// </summary>
    internal static List<WireReleaseApproval> PendingApprovals(WireReleaseEnvironment env) =>
        ((env.PreDeployApprovals ?? []).Concat(env.PostDeployApprovals ?? []))
        .Where(a => string.Equals(a.Status, "pending", StringComparison.OrdinalIgnoreCase))
        .Where(a => a.IsAutomated is not true)
        .OrderBy(a => a.Rank ?? 0)
        .ToList();

    internal static PendingApprovalDto PendingApproval(WireReleaseApproval a) =>
        new(a.Id, a.ApprovalType, a.Approver?.DisplayName ?? a.Approver?.UniqueName, a.CreatedOn);

    internal static ApprovalDto Approval(WireReleaseApproval a) => new(
        a.Id,
        a.Status,
        a.ApprovalType,
        a.ReleaseEnvironment?.Name,
        a.ApprovedBy?.DisplayName ?? a.ApprovedBy?.UniqueName,
        a.Comments,
        a.ModifiedOn);

    /// <summary>
    /// One stage, given the failed steps already resolved for it (the tool fetches their logs, so
    /// that part cannot be pure).
    /// </summary>
    internal static ReleaseEnvironmentDetailDto ReleaseEnvironment(
        WireReleaseEnvironment env, List<FailedStepDto> failedSteps, List<ReleaseTaskDto>? tasks = null,
        bool includeTasks = false)
    {
        var attempt = LatestAttempt(env);
        var pending = PendingApprovals(env).Select(PendingApproval).ToList();
        var jobs = ReleaseJobs(env);
        return new ReleaseEnvironmentDetailDto(
            env.Id,
            env.Name,
            env.Status,
            // On a green stage this only ever says "Approved"; everywhere else it is the signal.
            // An environment has no `failed` status: a failed deployment reports as `rejected`
            // with operationStatus PhaseFailed, so dropping this would make a broken deployment
            // indistinguishable from one a person turned down. It also separates "an agent is
            // running it" from "held at a manual intervention", both inProgress.
            string.Equals(env.Status, "succeeded", StringComparison.OrdinalIgnoreCase)
                ? null
                : attempt?.OperationStatus,
            // A first attempt says nothing; a later one says somebody retried.
            attempt is { Attempt: > 1 } ? attempt.Attempt : null,
            attempt?.QueuedOn,
            // lastModifiedOn is a finish time only once the stage has finished; while it runs it
            // is just when something last happened.
            attempt is not null && IsTerminalEnvironmentStatus(env.Status) ? attempt.LastModifiedOn : null,
            attempt?.RequestedFor?.DisplayName,
            pending.Count > 0 ? pending : null,
            failedSteps.Count > 0 ? failedSteps : null,
            tasks is { Count: > 0 } ? tasks : null,
            jobs.Count > 1 || (includeTasks && jobs.Count > 0) ? jobs : null);
    }

    /// <summary>
    /// The deployment jobs of the stage's latest attempt: phases in rank order, jobs as the
    /// service lists them, the same order <see cref="ReleaseTasks"/> walks. The job record is
    /// where the machine is named (<c>agentName</c>); its tasks carry the same name again.
    /// </summary>
    internal static List<ReleaseJobDto> ReleaseJobs(WireReleaseEnvironment env) =>
        LatestAttempt(env) is not { } attempt
            ? []
            : [.. (attempt.ReleaseDeployPhases ?? []).OrderBy(p => p.Rank ?? 0)
                .SelectMany(phase => (phase.DeploymentJobs ?? [])
                    .Select(j => j.Job)
                    .OfType<WireReleaseTask>()
                    .Select(j => new ReleaseJobDto(
                        phase.Name,
                        j.Name,
                        j.AgentName,
                        // Both spellings of success; partiallySucceeded is worth saying.
                        j.Status is { } s && (s.Equals("succeeded", StringComparison.OrdinalIgnoreCase) ||
                                              s.Equals("success", StringComparison.OrdinalIgnoreCase))
                            ? null
                            : j.Status,
                        j.StartTime,
                        j.FinishTime)))];

    /// <summary>
    /// Every task of the stage's latest attempt, in the order it ran, with the phase and job it
    /// sits under. Unlike <see cref="ReleaseFailedSteps"/> this lists what passed and what was
    /// skipped, since the caller asked what the stage runs. Tasks need <c>$expand=tasks</c>.
    /// </summary>
    internal static List<ReleaseTaskEntry> ReleaseTasks(WireReleaseEnvironment env)
    {
        var tasks = new List<ReleaseTaskEntry>();
        if (LatestAttempt(env) is not { } attempt)
        {
            return tasks;
        }
        foreach (var phase in (attempt.ReleaseDeployPhases ?? []).OrderBy(p => p.Rank ?? 0))
        {
            foreach (var job in phase.DeploymentJobs ?? [])
            {
                foreach (var task in (job.Tasks ?? []).OrderBy(t => t.Rank ?? 0))
                {
                    tasks.Add(new ReleaseTaskEntry(
                        new ReleaseTaskDto(
                            task.Id, phase.Name, job.Job?.Name, task.AgentName ?? job.Job?.AgentName,
                            task.Name, task.Status,
                            task.StartTime, task.FinishTime, null, null),
                        task.LogUrl));
                }
            }
        }
        return tasks;
    }

    /// <summary>
    /// The release around its stages. <paramref name="descriptionLimit"/> caps the one free-text
    /// field. An absent description arrives as <c>""</c>, not as a missing field, and the
    /// serializer only drops nulls.
    /// </summary>
    internal static ReleaseDetailDto ReleaseDetail(
        WireRelease r, List<ReleaseEnvironmentDetailDto> environments, SkippedDto? skipped,
        int descriptionLimit, string orgUrl, string? project) => new(
        r.Id,
        r.Name,
        r.ReleaseDefinition?.Name,
        string.Equals(r.Status, "active", StringComparison.OrdinalIgnoreCase) ? null : r.Status,
        r.CreatedOn,
        r.CreatedBy?.DisplayName,
        r.Reason,
        r.Description is { Length: > 0 } description
            ? Text.Truncate(description, descriptionLimit).Body
            : null,
        (r.Artifacts ?? []).Select(ReleaseArtifact).ToList() is { Count: > 0 } artifacts ? artifacts : null,
        environments,
        skipped,
        ReleaseUrl(orgUrl, project, r.Id));

    /// <summary>
    /// Whether a stage's status means it has stopped moving. <c>notStarted</c> is not terminal:
    /// it is what an untriggered stage reports, and a caller waiting for an automatic promotion is
    /// waiting for exactly that transition. An unrecognized status counts as terminal, so a waiter
    /// returns what it sees instead of polling an unknown state until the timeout.
    /// </summary>
    internal static bool IsTerminalEnvironmentStatus(string? status) => status switch
    {
        null => true,
        _ when status.Equals("notStarted", StringComparison.OrdinalIgnoreCase) => false,
        _ when status.Equals("inProgress", StringComparison.OrdinalIgnoreCase) => false,
        _ when status.Equals("queued", StringComparison.OrdinalIgnoreCase) => false,
        _ when status.Equals("scheduled", StringComparison.OrdinalIgnoreCase) => false,
        _ when status.Equals("undefined", StringComparison.OrdinalIgnoreCase) => false,
        _ => true,
    };

    // ------------------------------------------- what a release definition is configured to do

    /// <summary>
    /// Definition- or environment-scope variables, sorted by name so two reads of the same
    /// definition compare. A secret is reported by name with <c>isSecret</c> and no value. Azure
    /// DevOps already returns null for one; this enforces it here as well.
    /// </summary>
    internal static List<ReleaseVariableDto>? ReleaseVariables(
        Dictionary<string, WireReleaseVariable>? variables) =>
        (variables ?? [])
        .OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
        .Select(v => new ReleaseVariableDto(
            v.Key,
            v.Value?.IsSecret is true ? null : v.Value?.Value,
            v.Value?.IsSecret is true ? true : null,
            // Overridable at queue time is the interesting case; the default is not.
            v.Value?.AllowOverride is true ? true : null))
        .ToList() is { Count: > 0 } list ? list : null;

    /// <summary>
    /// The groups a scope pulls in, id and name. The names come from a separate lookup that may
    /// not have answered; the id still identifies the group.
    /// </summary>
    internal static List<VariableGroupDto>? VariableGroups(
        List<int>? ids, IReadOnlyDictionary<int, string> names) =>
        (ids ?? [])
        .Select(id => new VariableGroupDto(id, names.TryGetValue(id, out var name) ? name : null))
        .ToList() is { Count: > 0 } groups ? groups : null;

    /// <summary>
    /// One configured task. Empty inputs are dropped: a task's schema contributes every input it
    /// declares whether or not the definition set one.
    /// </summary>
    internal static ReleaseTaskConfigDto TaskConfig(WireWorkflowTask task) => new(
        task.Name,
        task.Version,
        task.Enabled is false ? true : null,
        Condition(task.Condition),
        (task.Inputs ?? [])
            .Where(i => !string.IsNullOrWhiteSpace(i.Value))
            .OrderBy(i => i.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(i => i.Key, i => i.Value!) is { Count: > 0 } inputs ? inputs : null);

    /// <summary>
    /// A task's or phase's run condition, unless it is a default the designer writes on its own.
    /// "succeededContinueOnError" is what the default checkbox produces.
    /// </summary>
    internal static string? Condition(string? condition) =>
        condition is { Length: > 0 } &&
        !condition.Equals("succeeded()", StringComparison.OrdinalIgnoreCase) &&
        !condition.Equals("succeededContinueOnError", StringComparison.OrdinalIgnoreCase)
            ? condition
            : null;

    /// <summary>
    /// Where a phase is set to run. Null when the phase has no <c>deploymentInput</c> worth
    /// reporting, such as a server-side phase at its defaults. <c>queueId</c> is a deployment
    /// group only on a machine-group phase; on an agent-based phase it is an agent queue.
    /// </summary>
    internal static DeployTargetConfigDto? DeployTarget(
        WireDeployPhase phase, IReadOnlyDictionary<int, string> deploymentGroupNames)
    {
        if (phase.DeploymentInput is not { } input)
        {
            return null;
        }
        var machineGroup = Targeting.IsMachineGroup(phase.PhaseType);
        var tags = Targeting.Tags(input.Tags);
        // One target at a time is the default; only the rolling options are worth reporting.
        var health = input.DeploymentHealthOption is { Length: > 0 } option &&
                     !option.Equals("OneTargetAtATime", StringComparison.OrdinalIgnoreCase)
            ? option
            : null;
        var target = new DeployTargetConfigDto(
            machineGroup && input.QueueId is { } groupId
                ? new DeploymentGroupRefDto(
                    groupId, deploymentGroupNames.TryGetValue(groupId, out var name) ? name : null)
                : null,
            !machineGroup && input.QueueId is > 0 ? input.QueueId : null,
            machineGroup && tags.Count > 0 ? tags : null,
            machineGroup && tags.Count == 0 ? true : null,
            health,
            health is not null && input.HealthPercent is > 0 ? input.HealthPercent : null,
            input.TimeoutInMinutes is > 0 ? input.TimeoutInMinutes : null,
            Condition(input.Condition));
        return target is
        {
            DeploymentGroup: null, AgentQueue: null, Tags: null, AllMachines: null,
            HealthOption: null, TimeoutMinutes: null, Condition: null,
        }
            ? null
            : target;
    }

    internal static ReleaseDeployPhaseDto DeployPhase(
        WireDeployPhase phase, IReadOnlyDictionary<int, string> deploymentGroupNames) => new(
        phase.Name,
        phase.PhaseType,
        DeployTarget(phase, deploymentGroupNames),
        (phase.WorkflowTasks ?? []).Select(TaskConfig).ToList() is { Count: > 0 } tasks ? tasks : null);

    internal static ReleaseDefinitionEnvironmentConfigDto ReleaseDefinitionEnvironment(
        WireReleaseDefEnvironmentDetail env, IReadOnlyDictionary<int, string> groupNames, bool includeTasks,
        IReadOnlyDictionary<int, string> deploymentGroupNames) => new(
        env.Id,
        env.Name,
        ReleaseVariables(env.Variables),
        VariableGroups(env.VariableGroups, groupNames),
        includeTasks && (env.DeployPhases ?? []).OrderBy(p => p.Rank ?? 0)
            .Select(p => DeployPhase(p, deploymentGroupNames)).ToList()
            is { Count: > 0 } phases
            ? phases
            : null);

    /// <summary>
    /// The deployment groups a definition's machine-group phases name, once each, in id order.
    /// Agent-based phases are skipped: their queue is not a group.
    /// </summary>
    internal static IReadOnlyList<int> ReferencedDeploymentGroups(WireReleaseDefinitionDetail d) =>
        [.. (d.Environments ?? [])
            .SelectMany(e => e.DeployPhases ?? [])
            .Where(p => Targeting.IsMachineGroup(p.PhaseType))
            .Select(p => p.DeploymentInput?.QueueId)
            .OfType<int>()
            .Distinct()
            .OrderBy(id => id)];

    /// <summary>
    /// One machine. Online and enabled is the state that deploys, so only other states are
    /// reported. Tags are sorted so machines with the same set read the same.
    /// </summary>
    internal static DeploymentMachineDto DeploymentMachine(WireDeploymentMachine machine) => new(
        machine.Id,
        machine.Agent?.Name,
        machine.Agent?.Status is { Length: > 0 } status &&
        !status.Equals("online", StringComparison.OrdinalIgnoreCase)
            ? status
            : null,
        machine.Agent?.Enabled is false ? true : null,
        machine.Agent?.Version,
        machine.Agent?.OsDescription?.Trim() is { Length: > 0 } os ? os : null,
        Targeting.Tags(machine.Tags).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList()
            is { Count: > 0 } tags ? tags : null);

    internal static List<DeploymentMachineDto>? DeploymentMachines(IEnumerable<WireDeploymentMachine>? machines) =>
        (machines ?? [])
        .OrderBy(m => m.Agent?.Name, StringComparer.OrdinalIgnoreCase)
        .Select(DeploymentMachine)
        .ToList() is { Count: > 0 } list ? list : null;

    /// <summary>
    /// A group, with its machines when asked. <c>machineCount</c> falls back to the machines in
    /// hand, so a target list can always be compared with the whole group.
    /// </summary>
    internal static DeploymentGroupDto DeploymentGroup(WireDeploymentGroup group, bool includeMachines) => new(
        group.Id,
        group.Name,
        group.Description is { Length: > 0 } description ? description : null,
        group.MachineCount ?? group.Machines?.Count,
        includeMachines ? DeploymentMachines(group.Machines) : null);

    /// <summary>
    /// Every variable group id a definition references, at either scope, once each. The name
    /// lookup gets these; the groups' contents are never read.
    /// </summary>
    internal static IReadOnlyList<int> ReferencedVariableGroups(WireReleaseDefinitionDetail d) =>
        [.. (d.VariableGroups ?? [])
            .Concat((d.Environments ?? []).SelectMany(e => e.VariableGroups ?? []))
            .Distinct()
            .OrderBy(id => id)];

    /// <summary>
    /// <paramref name="deploymentGroupNames"/> adds each phase's group name. Like the variable
    /// group names it comes from a lookup that may have failed; the id identifies the group anyway.
    /// </summary>
    internal static ReleaseDefinitionDetailDto ReleaseDefinitionDetail(
        WireReleaseDefinitionDetail d, IReadOnlyDictionary<int, string> groupNames, bool includeTasks,
        string orgUrl, string? project, IReadOnlyDictionary<int, string>? deploymentGroupNames = null) => new(
        d.Id,
        d.Name,
        string.Equals(d.Path, "\\", StringComparison.Ordinal) ? null : d.Path,
        TrimDescription(d.Description, d.Name),
        ReleaseVariables(d.Variables),
        VariableGroups(d.VariableGroups, groupNames),
        (d.Artifacts ?? []).Select(ReleaseArtifact).ToList() is { Count: > 0 } artifacts ? artifacts : null,
        (d.Environments ?? []).OrderBy(e => e.Rank ?? 0)
            .Select(e => ReleaseDefinitionEnvironment(
                e, groupNames, includeTasks, deploymentGroupNames ?? new Dictionary<int, string>()))
            .ToList(),
        ReleaseDefinitionUrl(orgUrl, project, d.Id));

    // ----------------------------------------------------------------- search results

    /// <summary>Snippets a code result keeps. `matches` still reports how many places matched.</summary>
    private const int MaxCodeSnippets = 3;

    internal static CodeSearchHitDto CodeSearchHit(WireCodeResult r, int bodyLimit, string orgUrl, string project)
    {
        var hits = r.Matches?.Content ?? [];
        var snippets = hits
            .Select(h => Text.FromHighlight(h.CodeSnippet))
            .OfType<string>()
            .Distinct()
            .Take(MaxCodeSnippets)
            .ToList();
        var (snippet, truncated) = Text.Truncate(
            snippets.Count > 0 ? string.Join("\n…\n", snippets) : null, bodyLimit);
        return new CodeSearchHitDto(
            r.Path,
            r.Repository?.Name,
            r.Versions is [{ BranchName: { Length: > 0 } branch }, ..] ? branch : null,
            hits.Count > 0 ? hits.Count : null, // a filename-only match has no content matches
            snippet,
            truncated,
            CodeUrl(orgUrl, project, r));
    }

    internal static WorkItemSearchHitDto WorkItemSearchHit(
        WireWorkItemSearchResult r, int bodyLimit)
    {
        int? id = int.TryParse(
            SearchField(r.Fields, "system.id"), CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        var (snippet, truncated) = Snippet(
            r.Hits, bodyLimit,
            // Fields already carried on the DTO: a highlight there would only repeat them.
            "system.id", "system.workitemtype", "system.title", "system.state", "system.assignedto",
            "system.tags");
        return new WorkItemSearchHitDto(
            id,
            SearchField(r.Fields, "system.workitemtype"),
            SearchField(r.Fields, "system.title"),
            SearchField(r.Fields, "system.state"),
            PersonName(SearchField(r.Fields, "system.assignedto")),
            SearchField(r.Fields, "system.changeddate") is { } changed &&
            DateTimeOffset.TryParse(changed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ts)
                ? ts
                : null,
            Tags(SearchField(r.Fields, "system.tags")),
            snippet,
            truncated);
    }

    internal static WikiSearchHitDto WikiSearchHit(WireWikiResult r, int bodyLimit, string orgUrl, string project)
    {
        // The path names the page. A highlight on the file name would only repeat it.
        var (snippet, truncated) = Snippet(r.Hits, bodyLimit, "fileNames");
        return new WikiSearchHitDto(r.Path, r.Wiki?.Name, snippet, truncated, WikiUrl(orgUrl, project, r));
    }

    /// <summary>
    /// The matched text of one result: every highlight not on an excluded field, deduplicated,
    /// joined and truncated at the body limit.
    /// </summary>
    internal static (string? Snippet, bool? Truncated) Snippet(
        List<WireSearchHit>? hits, int bodyLimit, params string[] excludedFields)
    {
        // Exclusion is by prefix: the service reports variants of a field ("fileNames",
        // "fileNames.pattern") that all carry the same text.
        var parts = (hits ?? [])
            .Where(h => h.FieldReferenceName is not { } field || !excludedFields.Any(f =>
                field.StartsWith(f, StringComparison.OrdinalIgnoreCase) &&
                (field.Length == f.Length || field[f.Length] == '.')))
            .SelectMany(h => h.Highlights ?? [])
            .Select(Text.FromHighlight)
            .OfType<string>()
            .Distinct()
            .ToList();
        return Text.Truncate(parts.Count > 0 ? string.Join(" … ", parts) : null, bodyLimit);
    }

    /// <summary>
    /// Search returns fields as a flat string dictionary with lower-cased reference names
    /// ("system.id"), matched case-insensitively in case that casing is not universal.
    /// </summary>
    internal static string? SearchField(Dictionary<string, string?>? fields, string name)
    {
        if (fields is null)
        {
            return null;
        }
        if (fields.TryGetValue(name, out var direct))
        {
            return direct;
        }
        return fields.FirstOrDefault(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>Search renders identities as "Display Name &lt;email&gt;". Keep the name.</summary>
    internal static string? PersonName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var bracket = value.IndexOf('<');
        return bracket > 0 ? value[..bracket].TrimEnd() : value;
    }

    // ------------------------------------------------------------------ field helpers

    internal static string? Str(Dictionary<string, JsonElement>? fields, string name) =>
        fields is not null && fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static int? Int(Dictionary<string, JsonElement>? fields, string name) =>
        // The ValueKind check is not redundant: TryGetInt32 throws rather than returning false
        // when the element is not a number, which a custom field with a text value routinely is.
        fields is not null && fields.TryGetValue(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var i)
            ? i
            : null;

    /// <summary>
    /// The scheduling fields are doubles: half an hour of remaining work and half a story point
    /// are ordinary values, and <see cref="Int"/> would round them away silently. Same ValueKind
    /// guard, for the same reason.
    /// </summary>
    internal static double? Number(Dictionary<string, JsonElement>? fields, string name) =>
        fields is not null && fields.TryGetValue(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d)
            ? d
            : null;

    internal static DateTimeOffset? Date(Dictionary<string, JsonElement>? fields, string name) =>
        Str(fields, name) is { } text &&
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ts)
            ? ts
            : null;

    /// <summary>Identity fields are objects. Only the display name is worth carrying.</summary>
    internal static string? Person(Dictionary<string, JsonElement>? fields, string name)
    {
        if (fields is null || !fields.TryGetValue(name, out var value))
        {
            return null;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Object when value.TryGetProperty("displayName", out var dn) => dn.GetString(),
            _ => null,
        };
    }

    private static string? AttributeString(Dictionary<string, JsonElement>? attributes, string name) =>
        attributes is not null && attributes.TryGetValue(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static List<string>? Tags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags))
        {
            return null;
        }
        var split = tags.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        return split.Count > 0 ? split : null;
    }

    /// <summary>refs/heads/main -> main. The prefix is always the same, so it is noise.</summary>
    internal static string? ShortBranch(string? refName) => refName switch
    {
        null => null,
        var r when r.StartsWith("refs/heads/", StringComparison.Ordinal) => r["refs/heads/".Length..],
        var r => r,
    };

    /// <summary>System.LinkTypes.Hierarchy-Reverse -> Hierarchy-Reverse.</summary>
    internal static string? ShortRelation(string? rel) => rel switch
    {
        null => null,
        var r when r.StartsWith("System.LinkTypes.", StringComparison.Ordinal) => r["System.LinkTypes.".Length..],
        var r when r.StartsWith("Microsoft.VSTS.Common.", StringComparison.Ordinal) =>
            r["Microsoft.VSTS.Common.".Length..],
        var r => r,
    };

    /// <summary>The trailing id of a .../_apis/wit/workItems/123 url, or null for other link targets.</summary>
    internal static int? LinkedWorkItemId(string? url)
    {
        if (url is null || url.IndexOf("/_apis/wit/workItems/", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return null;
        }
        var tail = url[(url.LastIndexOf('/') + 1)..];
        return int.TryParse(tail, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>An area/iteration path equal to the project itself carries no information.</summary>
    internal static string? TrimPath(string? path, string? project) =>
        string.IsNullOrWhiteSpace(path) || string.Equals(path, project, StringComparison.OrdinalIgnoreCase)
            ? null
            : path;

    internal static string? TrimDescription(string? description, string? name)
    {
        if (string.IsNullOrWhiteSpace(description) ||
            string.Equals(description, name, StringComparison.OrdinalIgnoreCase))
        {
            return null; // boilerplate: repeats the name or is empty
        }
        return description.Length <= 100 ? description : Text.Cut(description, 100) + "…";
    }

    // ------------------------------------------------------------------- browser links
    //
    // The REST `url` fields point at the API, which a person cannot open. These build the address
    // an agent can hand to a human.

    internal static string? PullRequestUrl(string orgUrl, WirePullRequest pr) =>
        pr.Repository?.Project?.Name is { } project && pr.Repository?.Name is { } repo
            ? $"{orgUrl}/{Escape(project)}/_git/{Escape(repo)}/pullrequest/{pr.PullRequestId}"
            : null;

    internal static string? WorkItemUrl(string orgUrl, string? project, int id) =>
        project is null ? null : $"{orgUrl}/{Escape(project)}/_workitems/edit/{id}";

    internal static string? RunUrl(string orgUrl, string? project, int id) =>
        project is null ? null : $"{orgUrl}/{Escape(project)}/_build/results?buildId={id}";

    /// <summary>
    /// The release progress view, the page showing stages and approvals. Not _releaseDefinition,
    /// which is the editor. Release links stay on the dev.azure.com host; only the API moved to
    /// vsrm.
    /// </summary>
    internal static string? ReleaseUrl(string orgUrl, string? project, int releaseId) =>
        project is null
            ? null
            : $"{orgUrl}/{Escape(project)}/_releaseProgress?_a=release-pipeline-progress&releaseId={releaseId}";

    internal static string? ReleaseDefinitionUrl(string orgUrl, string? project, int definitionId) =>
        project is null ? null : $"{orgUrl}/{Escape(project)}/_release?definitionId={definitionId}";

    internal static string? BuildDefinitionUrl(string orgUrl, string? project, int definitionId) =>
        project is null ? null : $"{orgUrl}/{Escape(project)}/_build?definitionId={definitionId}";

    /// <summary>
    /// A build definition as configuration. <paramref name="taskNames"/> is the task catalog by
    /// id, which may be empty when the catalog could not be read; a step then names its task id.
    /// </summary>
    internal static BuildDefinitionDetailDto BuildDefinitionDetail(
        WireBuildDefinitionDetail d, IReadOnlyDictionary<string, string> taskNames, bool includeSteps,
        string orgUrl, string? project)
    {
        var yaml = d.Process?.Type == 2;
        return new(
            d.Id,
            d.Name,
            string.Equals(d.Path, "\\", StringComparison.Ordinal) ? null : d.Path,
            d.Revision,
            d.DraftOf?.Id,
            d.Queue?.Name,
            d.Queue?.Pool?.Name is { } pool && pool != d.Queue.Name ? pool : null,
            d.Repository?.Type,
            Deployments.TfvcWorkspace(TfvcMappingJson(d)) is { Count: > 0 } mappings ? mappings : null,
            (d.Triggers ?? []).Select(BuildTrigger).ToList() is { Count: > 0 } triggers ? triggers : null,
            ReleaseVariables(d.Variables),
            (d.VariableGroups ?? []).Select(g => new VariableGroupDto(g.Id, g.Name)).ToList()
                is { Count: > 0 } groups ? groups : null,
            yaml ? d.Process?.YamlFilename : null,
            includeSteps && !yaml
                ? (d.Process?.Phases ?? []).Select(p => new BuildPhaseConfigDto(
                        p.Name, Condition(p.Condition),
                        (p.Steps ?? []).Select(s => BuildStep(s, taskNames)).ToList()))
                    .ToList() is { Count: > 0 } phases ? phases : null
                : null,
            BuildDefinitionUrl(orgUrl, project, d.Id));
    }

    internal static string? TfvcMappingJson(WireBuildDefinitionDetail d) =>
        d.Repository?.Properties?.GetValueOrDefault("tfvcMapping");

    internal static BuildStepConfigDto BuildStep(WireBuildStep s, IReadOnlyDictionary<string, string> taskNames) => new(
        s.DisplayName,
        TaskLabel(s.Task, taskNames),
        s.Enabled is false ? true : null,
        Condition(s.Condition),
        (s.Inputs ?? [])
            .Where(i => !string.IsNullOrWhiteSpace(i.Value))
            .OrderBy(i => i.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(i => i.Key, i => i.Value!) is { Count: > 0 } inputs ? inputs : null);

    /// <summary><c>Npm@1.*</c>, or the task id in place of the name when the catalog lacks it.</summary>
    internal static string? TaskLabel(WireBuildTaskRef? task, IReadOnlyDictionary<string, string> taskNames)
    {
        if (task?.Id is not { Length: > 0 } id)
        {
            return null;
        }
        var name = taskNames.TryGetValue(id, out var known) ? known : id;
        return task.VersionSpec is { Length: > 0 } version ? $"{name}@{version}" : name;
    }

    internal static BuildTriggerDto BuildTrigger(WireBuildTrigger t) => new(
        t.TriggerType,
        t.BranchFilters is { Count: > 0 } branches ? branches : null,
        t.PathFilters is { Count: > 0 } paths ? paths : null,
        t.BatchChanges is true ? true : null,
        (t.Schedules ?? []).Select(s => new BuildScheduleDto(
                s.DaysToBuild is { } days ? days.ToString() : null,
                $"{s.StartHours ?? 0:00}:{s.StartMinutes ?? 0:00}",
                s.TimeZoneId,
                s.BranchFilters is { Count: > 0 } b ? b : null))
            .ToList() is { Count: > 0 } schedules ? schedules : null);

    /// <summary>A $/-rooted path is TFVC and browses under _versionControl. Anything else is git.</summary>
    internal static string? CodeUrl(string orgUrl, string project, WireCodeResult r) =>
        r.Path is not { Length: > 0 } path
            ? null
            : path.StartsWith("$/", StringComparison.Ordinal)
                ? $"{orgUrl}/{Escape(project)}/_versionControl?path={Escape(path)}"
                : r.Repository?.Name is { } repo
                    ? $"{orgUrl}/{Escape(project)}/_git/{Escape(repo)}?path={Escape(path)}"
                    : null;

    internal static string? WikiUrl(string orgUrl, string project, WireWikiResult r) =>
        r.Wiki?.Name is { } wiki && r.Path is { Length: > 0 } path
            ? $"{orgUrl}/{Escape(project)}/_wiki/wikis/{Escape(wiki)}?pagePath={Escape(path)}"
            : null;

    private static string Escape(string segment) => Uri.EscapeDataString(segment);
}
