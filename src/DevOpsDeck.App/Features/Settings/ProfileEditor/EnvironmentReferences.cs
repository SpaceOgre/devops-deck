using System.Globalization;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What kind of place names an environment.</summary>
public enum EnvironmentReferenceKind
{
    /// <summary>A deploy target's <c>environment</c> (<c>deployments.targets[i]</c>).</summary>
    Target,

    /// <summary>A deploy mode's <c>environments</c> entry (<c>deployments.deploy.modes[i].environments[j]</c>).</summary>
    DeployMode,

    /// <summary><c>release.productionEnvironment</c>.</summary>
    ProductionEnvironment,

    /// <summary>An app's own-pipeline Deploy's <c>environments</c> entry (<c>deployments.appDeploys[i].environments[j]</c>).</summary>
    AppDeploy,
}

/// <summary>One place in a profile that names an environment.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Index">The target's, the mode's or the app deploy's index (0 for the production environment).</param>
/// <param name="Entry">The entry in a mode's environments, else 0.</param>
public sealed record EnvironmentReference(EnvironmentReferenceKind Kind, int Index, int Entry = 0);

/// <summary>
/// The places in a profile's tree that name an environment by name: every deploy target's <c>environment</c>, every deploy
/// mode's <c>environments</c> entry, every app deploy's (<c>deployments.appDeploys[i].environments</c>) and
/// <c>release.productionEnvironment</c> (nothing else names one: Redeploy sends the
/// environment the user picks, <c>parameterDefaults</c> and a mode's <c>parameters</c> are the pipeline's own values).
/// Settings › Team profile's Environments form renames them with the environment, and asks before removing an environment they
/// use. Names compare ignoring case, as the reader does. No Avalonia types.
/// </summary>
public static class EnvironmentReferences
{
    /// <summary>Every place in <paramref name="root"/> that names <paramref name="name"/>, in the file's order.</summary>
    public static IReadOnlyList<EnvironmentReference> Find(JsonObject? root, string name)
    {
        var found = new List<EnvironmentReference>();
        if (root is null || string.IsNullOrWhiteSpace(name))
        {
            return found;
        }

        if (ProfileNodes.At(root, "deployments.targets") is JsonArray targets)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                if (targets[i] is JsonObject target && Same(ProfileNodes.Text(target, "environment"), name))
                {
                    found.Add(new EnvironmentReference(EnvironmentReferenceKind.Target, i));
                }
            }
        }

        Lists(root, "deployments.deploy.modes", EnvironmentReferenceKind.DeployMode, name, found);
        Lists(root, "deployments.appDeploys", EnvironmentReferenceKind.AppDeploy, name, found);

        if (ProfileNodes.Object(root, "release") is { } release && ProfileNodes.Has(release, "productionEnvironment")
            && Same(ProfileNodes.Text(release, "productionEnvironment"), name))
        {
            found.Add(new EnvironmentReference(EnvironmentReferenceKind.ProductionEnvironment, 0));
        }

        return found;
    }

    // Each entry of the array at path whose "environments" lists name: one reference per entry of that list.
    private static void Lists(JsonObject root, string path, EnvironmentReferenceKind kind, string name, List<EnvironmentReference> found)
    {
        if (ProfileNodes.At(root, path) is not JsonArray entries)
        {
            return;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is JsonObject entry && ProfileNodes.Array(entry, "environments") is { } environments)
            {
                for (var j = 0; j < environments.Count; j++)
                {
                    if (environments[j] is JsonValue value && value.TryGetValue<string>(out var text) && Same(text, name))
                    {
                        found.Add(new EnvironmentReference(kind, i, j));
                    }
                }
            }
        }
    }

    // The environments list a mode or app deploy reference sits in.
    private static JsonArray? ListOf(JsonObject root, EnvironmentReference reference) => reference.Kind switch
    {
        EnvironmentReferenceKind.DeployMode => ProfileNodes.At(root, $"deployments.deploy.modes[{reference.Index}].environments") as JsonArray,
        EnvironmentReferenceKind.AppDeploy => ProfileNodes.At(root, $"deployments.appDeploys[{reference.Index}].environments") as JsonArray,
        EnvironmentReferenceKind.Target or EnvironmentReferenceKind.ProductionEnvironment => null,
    };

    /// <summary>Writes <paramref name="name"/> at every place of <paramref name="references"/> (a rename).</summary>
    public static void Rename(JsonObject root, IReadOnlyList<EnvironmentReference> references, string name)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(references);
        foreach (var reference in references)
        {
            switch (reference.Kind)
            {
                case EnvironmentReferenceKind.Target when ProfileNodes.ObjectAt(root, $"deployments.targets[{reference.Index}]") is { } target:
                    ProfileNodes.Set(target, "environment", JsonValue.Create(name));
                    break;
                case EnvironmentReferenceKind.DeployMode or EnvironmentReferenceKind.AppDeploy
                    when ListOf(root, reference) is { } environments && reference.Entry < environments.Count:
                    environments[reference.Entry] = JsonValue.Create(name);
                    break;
                case EnvironmentReferenceKind.ProductionEnvironment when ProfileNodes.Object(root, "release") is { } release:
                    ProfileNodes.Set(release, "productionEnvironment", JsonValue.Create(name));
                    break;
            }
        }
    }

    /// <summary>
    /// The apps whose every target is among <paramref name="references"/>: removing the environment removes their last
    /// target, and with it their own-pipeline Deploy (<c>appDeploys</c>), which then names an app no target has.
    /// </summary>
    public static IReadOnlyList<string> AppsLeftWithoutTargets(JsonObject? root, IReadOnlyList<EnvironmentReference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (root is null || ProfileNodes.At(root, "deployments.targets") is not JsonArray targets)
        {
            return [];
        }

        var removed = references.Where(r => r.Kind == EnvironmentReferenceKind.Target).Select(r => r.Index).ToHashSet();
        string AppOf(int i) => (targets[i] as JsonObject is { } target ? ProfileNodes.Text(target, "app") : string.Empty).Trim();
        var kept = Enumerable.Range(0, targets.Count).Where(i => !removed.Contains(i)).Select(AppOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. removed.Where(i => i < targets.Count).Select(AppOf).Where(a => !kept.Contains(a)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Takes out every place of <paramref name="references"/>: the targets on the environment, its entries in deploy modes,
    /// and <c>release.productionEnvironment</c>; and the own-pipeline Deploy of an app whose last target goes with it.
    /// Removed from the last to the first, so the indexes stay true.
    /// </summary>
    public static void Remove(JsonObject root, IReadOnlyList<EnvironmentReference> references)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(references);
        var appsGone = AppsLeftWithoutTargets(root, references);
        foreach (var reference in references.OrderByDescending(r => r.Index).ThenByDescending(r => r.Entry))
        {
            switch (reference.Kind)
            {
                case EnvironmentReferenceKind.Target when ProfileNodes.At(root, "deployments.targets") is JsonArray targets && reference.Index < targets.Count:
                    targets.RemoveAt(reference.Index);
                    break;
                case EnvironmentReferenceKind.DeployMode or EnvironmentReferenceKind.AppDeploy
                    when ListOf(root, reference) is { } environments && reference.Entry < environments.Count:
                    environments.RemoveAt(reference.Entry);
                    break;
                case EnvironmentReferenceKind.ProductionEnvironment when ProfileNodes.Object(root, "release") is { } release:
                    ProfileNodes.Remove(release, "productionEnvironment");
                    break;
            }
        }

        foreach (var app in appsGone)
        {
            AppDeploysEditor.RemoveFor(root, app);
        }
    }

    /// <summary>The places in words: <c>6 targets, 2 deploy modes, 1 app deploy and the release's production environment</c>; empty for none.</summary>
    public static string Describe(IReadOnlyList<EnvironmentReference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        var parts = new List<string>();
        var targets = references.Count(r => r.Kind == EnvironmentReferenceKind.Target);
        var modes = references.Where(r => r.Kind == EnvironmentReferenceKind.DeployMode).Select(r => r.Index).Distinct().Count();
        if (targets > 0)
        {
            parts.Add(WordText.Count(targets, "target"));
        }

        if (modes > 0)
        {
            parts.Add(WordText.Count(modes, "deploy mode"));
        }

        var apps = references.Where(r => r.Kind == EnvironmentReferenceKind.AppDeploy).Select(r => r.Index).Distinct().Count();
        if (apps > 0)
        {
            parts.Add(WordText.Count(apps, "app deploy"));
        }

        if (references.Any(r => r.Kind == EnvironmentReferenceKind.ProductionEnvironment))
        {
            parts.Add("the release's production environment");
        }

        return WordText.Join(parts);
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
