using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// A profile as a JSON document, for the profile editor and Export: the text of a <c>*.profile.json</c> file read into a
/// tree whose properties keep their order, so a change to one section leaves every other property, known or not, where
/// it was. Comments are skipped when the text is read into a tree, so a change made through the tree (a form) drops
/// them; the text itself, as imported or typed, keeps them until then.
/// </summary>
public static class ProfileDocument
{
    /// <summary>The paths of the three properties the connection decides; the editor never changes them.</summary>
    public const string OrganizationUrlKey = "organizationUrl";

    /// <inheritdoc cref="OrganizationUrlKey"/>
    public const string ProjectKey = "project";

    /// <inheritdoc cref="OrganizationUrlKey"/>
    public const string TeamKey = "team";

    private static readonly JsonDocumentOptions _read = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonNodeOptions _nodes = new() { PropertyNameCaseInsensitive = false };

    private static readonly JsonWriterOptions _write = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The text as a tree, or null when it is not a JSON object (comments and trailing commas allowed).</summary>
    public static JsonObject? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text, _nodes, _read) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The tree as the file is written: two-space indents, properties in their order, a final new line.</summary>
    public static string Write(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, _write))
        {
            root.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    /// <summary>Whether two texts hold the same profile: the same tree, whatever the comments and spacing.</summary>
    public static bool SameContent(string? a, string? b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        return TryParse(a) is { } left && TryParse(b) is { } right && JsonNode.DeepEquals(left, right);
    }

    /// <summary>A profile with only the connection's organisation, project and team.</summary>
    public static JsonObject Empty(string organizationUrl, string project, string team) => new()
    {
        [OrganizationUrlKey] = organizationUrl,
        [ProjectKey] = project,
        [TeamKey] = team,
    };

    /// <summary>
    /// The document of a connection whose profile was imported before the file was kept with it: the sections it keeps,
    /// written in the example profile's order, after the connection's organisation, project and team. What the connection
    /// never kept (the profile's name, its repositories and pipelines, unknown properties) is not there.
    /// </summary>
    public static JsonObject FromConnection(ConnectionProfile profile, string organizationUrl, string project, string team)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var root = Empty(organizationUrl, project, team);
        if (profile.Environments is { Count: > 0 } environments)
        {
            root["environments"] = new JsonArray([.. environments.Select(Environment)]);
        }

        if (profile.Release is { } release)
        {
            root["release"] = Release(release);
        }

        if (profile.MergeQueue is { } queue)
        {
            root["mergeQueue"] = MergeQueue(queue);
        }

        if (profile.PullRequests is { } pullRequests)
        {
            root["pullRequests"] = Pruned(new JsonObject { ["defaultMergeStrategy"] = Strategy(pullRequests.DefaultMergeStrategy) });
        }

        if (profile.Deployments is { } deployments)
        {
            root["deployments"] = Deployments(deployments);
        }

        if (profile.Versioning is { } versioning)
        {
            root["versioning"] = Versioning(versioning);
        }

        return root;
    }

    /// <summary>The file's name for a merge strategy (<c>noFastForward</c>), or null for none.</summary>
    public static string? Strategy(PullRequestMergeStrategy? strategy) => strategy switch
    {
        null or PullRequestMergeStrategy.Unknown => null,
        _ => JsonNamingPolicy.CamelCase.ConvertName(strategy.Value.ToString()),
    };

    private static JsonObject Environment(EnvironmentSettings environment)
    {
        var node = new JsonObject { ["name"] = environment.Name, ["colour"] = environment.Colour, ["workItemField"] = environment.WorkItemField };
        if (environment.Production)
        {
            node["production"] = true;
        }

        return Pruned(node);
    }

    private static JsonObject Release(ReleaseRhythm release) => Pruned(new JsonObject
    {
        ["sprintWeeks"] = release.SprintWeeks,
        ["testWeeks"] = release.TestWeeks,
        ["releasingDays"] = release.ReleasingDays,
        ["productionEnvironment"] = release.ProductionEnvironment,
        ["freezeFallback"] = release.FreezeFallback,
        ["prodDay"] = release.ProdDay,
    });

    private static JsonObject MergeQueue(MergeQueueSettings queue) => Pruned(new JsonObject
    {
        ["statusContext"] = queue.StatusContext,
        ["joinedBy"] = queue.JoinedBy,
        ["priorityLabel"] = queue.PriorityLabel,
        ["runTag"] = queue.RunTag,
        ["priorityNote"] = queue.PriorityNote,
        ["joinNote"] = queue.JoinNote,
        ["statuses"] = queue.Statuses is { } statuses
            ? new JsonArray([.. statuses.Select(s => Pruned(new JsonObject { ["means"] = s.Means, ["text"] = s.Text, ["state"] = s.State }))])
            : null,
        ["waitingActivity"] = queue.WaitingActivity,
    });

    private static JsonObject Deployments(DeploymentSettings deployments)
    {
        var node = new JsonObject
        {
            ["targets"] = new JsonArray([.. (deployments.Targets ?? []).Select(Target)]),
            ["parameterDefaults"] = Map(deployments.ParameterDefaults),
        };
        if (deployments.Deploy is { } deploy)
        {
            node["deploy"] = Pruned(new JsonObject
            {
                ["pipeline"] = deploy.Pipeline,
                ["modes"] = deploy.Modes is null ? null : new JsonArray([.. deploy.Modes.Select(Mode)]),
                ["parts"] = Parts(deploy.Parts),
            });
        }

        if (deployments.Redeploy is { } redeploy)
        {
            node["redeploy"] = Redeploy(redeploy);
        }

        if (deployments.PipelineParameterDefaults is { } defaults)
        {
            node["pipelineParameterDefaults"] = new JsonArray([.. defaults.Select(d => (JsonNode?)Pruned(new JsonObject
            {
                ["pipeline"] = d.Pipeline,
                ["parameters"] = Map(d.Parameters),
            }))]);
        }

        if (deployments.AppDeploys is { } apps)
        {
            node["appDeploys"] = new JsonArray([.. apps.Select(a => (JsonNode?)Pruned(new JsonObject
            {
                ["app"] = a.App,
                ["pipeline"] = a.Pipeline,
                ["environments"] = Names(a.Environments),
                ["redeploy"] = a.Redeploy is null ? null : Redeploy(a.Redeploy),
            }))]);
        }

        return Pruned(node);
    }

    private static JsonObject Redeploy(RedeploySettings redeploy) => Pruned(new JsonObject
    {
        ["pipeline"] = redeploy.Pipeline,
        ["environmentParameter"] = redeploy.EnvironmentParameter,
        ["sourceRunParameter"] = redeploy.SourceRunParameter,
        ["parts"] = Parts(redeploy.Parts),
    });

    // One group is written as the one map every older profile has; "or" as a list of maps.
    private static JsonNode? When(IReadOnlyList<IReadOnlyDictionary<string, string>>? when) => when switch
    {
        null => null,
        [var one] => Map(one),
        _ => new JsonArray([.. when.Select(g => (JsonNode?)Map(g))]),
    };

    private static JsonArray? Names(IReadOnlyList<string>? names) =>
        names is null ? null : new JsonArray([.. names.Select(e => (JsonNode?)JsonValue.Create(e))]);

    private static JsonObject Target(DeployTarget target) => Pruned(new JsonObject
    {
        ["app"] = target.App,
        ["environment"] = target.Environment,
        ["pipelines"] = new JsonArray([.. target.Pipelines.Select(p => (JsonNode?)JsonValue.Create(p))]),
        ["stage"] = target.Stage,
        ["runTag"] = target.RunTag,
        ["source"] = target.Source == DeploySource.Branch ? "branch" : "tag",
        ["when"] = When(target.When),
        ["runs"] = target.Runs,
        ["rollback"] = target.Rollback,
    });

    private static JsonObject Mode(DeployMode mode) => Pruned(new JsonObject
    {
        ["name"] = mode.Name,
        ["ref"] = mode.Ref,
        ["branches"] = Names(mode.Branches),
        ["defaultBranch"] = mode.DefaultBranch,
        ["parameters"] = Map(mode.Parameters),
        ["environments"] = Names(mode.Environments),
        ["parts"] = Parts(mode.Parts),
    });

    private static JsonArray? Parts(IReadOnlyList<DeployPart>? parts) => parts is null
        ? null
        : new JsonArray([.. parts.Select(p => (JsonNode?)Pruned(new JsonObject { ["parameter"] = p.Parameter, ["label"] = p.Label, ["default"] = p.Default }))]);

    private static JsonObject Versioning(VersioningSettings versioning) => Pruned(new JsonObject
    {
        ["repository"] = versioning.Repository,
        ["tag"] = versioning.Tag,
        ["mainBranch"] = versioning.MainBranch,
        ["releaseBranch"] = versioning.ReleaseBranch,
        ["perSprint"] = versioning.PerSprint,
        ["freezeWindowDays"] = versioning.FreezeWindowDays is null
            ? null
            : new JsonArray([.. versioning.FreezeWindowDays.Select(d => (JsonNode?)JsonValue.Create(d))]),
    });

    private static JsonObject? Map(IReadOnlyDictionary<string, string>? values) => values is null
        ? null
        : new JsonObject(values.Select(v => KeyValuePair.Create(v.Key, (JsonNode?)JsonValue.Create(v.Value))));

    // Properties left out of the file are absent, not null.
    private static JsonObject Pruned(JsonObject node)
    {
        foreach (var key in node.Where(p => p.Value is null).Select(p => p.Key).ToList())
        {
            node.Remove(key);
        }

        return node;
    }
}
