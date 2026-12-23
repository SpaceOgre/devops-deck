using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// <c>deployments.appDeploys</c>: apps Deploy queues their own pipeline for, as it is (no ref, no parameters), instead of
/// the Deploy pipeline. The one owner of that list in the form: it reads it, writes it, and answers for an app (renames,
/// removals and the Targets page's "Deployed with" ask it, never the list itself). Shown on the Targets page as the chosen
/// app's choice (<see cref="ChoiceFor"/>), not on the Deploy tab. No Avalonia types.
/// </summary>
public sealed partial class AppDeploysEditor : ObservableObject
{
    private const string Key = "appDeploys";
    private const string Path = "deployments.appDeploys";

    private readonly DeploymentsForm _form;

    internal AppDeploysEditor(DeploymentsForm form) => _form = form;

    /// <summary>Every entry, in the file's order.</summary>
    public ObservableCollection<AppDeployEditor> Entries { get; } = [];

    public bool IsEmpty => Entries.Count == 0;

    /// <summary>Entries naming an app with no targets (no app shows them), or null: "appDeploys also names old-app, …".</summary>
    [ObservableProperty]
    public partial string? UnshownNote { get; private set; }

    /// <summary>Adds an entry for the first app that has none (pipeline 0, which the draft reports until one is picked).</summary>
    [RelayCommand]
    public void Add()
    {
        var taken = Entries.Select(e => e.App).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var app = _form.Apps.Select(a => a.Name).FirstOrDefault(n => !taken.Contains(n)) ?? _form.Apps.Select(a => a.Name).FirstOrDefault() ?? string.Empty;
        SetOwnPipeline(app, own: true);
    }

    /// <summary>
    /// The Targets page's "Deployed with" for <paramref name="app"/>: its first entry, or none. The choice reads the app's
    /// name when it writes (<see cref="DeployAppItem.WrittenName"/>), so a rename typed since the form read the draft counts.
    /// </summary>
    public AppDeployChoice ChoiceFor(DeployAppItem app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var mine = Entries.Where(e => Same(e.App, app.WrittenName)).ToList();
        return new AppDeployChoice(this, () => app.WrittenName, mine.FirstOrDefault(), mine.Count);
    }

    /// <summary>Whether an entry for <paramref name="app"/> has a problem (its row in the apps list shows one).</summary>
    internal bool HasProblemFor(string app, ProfileDraft draft) =>
        Entries.Any(e => Same(e.App, app) && draft.FirstUnder(e.Path) is not null);

    /// <summary>Gives <paramref name="app"/> its own pipeline (one entry, pipeline still to pick) or takes every entry of it away.</summary>
    internal void SetOwnPipeline(string app, bool own) => _form.Structural(root =>
    {
        if (own)
        {
            if (!EntriesOf(root, app).Any())
            {
                ProfileNodes.EnsureArray(ProfileNodes.EnsureObject(root, "deployments"), Key)
                    .Add((JsonNode)new JsonObject { ["app"] = app, ["pipeline"] = 0 });
            }
        }
        else
        {
            RemoveFor(root, app);
        }
    });

    // --- Answers for an app, on the draft's tree (renames and removals of an app) ---------------------------------

    /// <summary>The entries that name <paramref name="app"/> (ignoring case and spaces at either end).</summary>
    internal static IEnumerable<JsonObject> EntriesOf(JsonObject root, string app) =>
        (ProfileNodes.At(root, Path) as JsonArray ?? []).OfType<JsonObject>().Where(e => Same(ProfileNodes.Text(e, "app"), app));

    /// <summary>Removes <paramref name="app"/>'s entries, and the list once empty.</summary>
    internal static void RemoveFor(JsonObject root, string app)
    {
        if (ProfileNodes.At(root, Path) is not JsonArray entries)
        {
            return;
        }

        foreach (var entry in EntriesOf(root, app).ToList())
        {
            entries.Remove(entry);
        }

        if (entries.Count == 0 && ProfileNodes.ObjectAt(root, "deployments") is { } section)
        {
            ProfileNodes.Remove(section, Key);
        }
    }

    /// <summary>Renames <paramref name="before"/> to <paramref name="after"/> in its entries.</summary>
    internal static void Rename(JsonObject root, string before, string after)
    {
        foreach (var entry in EntriesOf(root, before))
        {
            ProfileNodes.Set(entry, "app", JsonValue.Create(after));
        }
    }

    // --- Loading -----------------------------------------------------------------------------------------------------

    /// <param name="section">The <c>deployments</c> object.</param>
    /// <param name="environmentsOf">Each app's targets' environments, by app name (ignoring case).</param>
    internal void Load(JsonObject? section, IReadOnlyDictionary<string, IReadOnlyList<string>> environmentsOf)
    {
        Entries.Clear();
        var entries = section is null ? null : ProfileNodes.Array(section, Key);
        for (var i = 0; i < (entries?.Count ?? 0); i++)
        {
            var entry = new AppDeployEditor(_form, i);
            var app = ProfileNodes.Text(entries![i] as JsonObject, "app").Trim();
            entry.Load(entries[i] as JsonObject, environmentsOf.TryGetValue(app, out var environments) ? environments : []);
            Entries.Add(entry);
        }

        var unshown = Entries.Select(e => e.App?.Trim() ?? string.Empty)
            .Where(a => !environmentsOf.ContainsKey(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(a => a.Length == 0 ? "an entry without an app" : a)
            .ToList();
        UnshownNote = unshown.Count == 0
            ? null
            : $"appDeploys also names {string.Join(", ", unshown)}, with no targets here: edit it as JSON.";
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        foreach (var entry in Entries)
        {
            entry.ShowErrors(draft);
        }
    }

    private static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>How the Deploy action deploys one app (the Targets page's "Deployed with").</summary>
/// <param name="Own">True: the app's own pipeline, as it is; false: the Deploy tab's pipeline and modes.</param>
/// <param name="Text">The choice in words.</param>
public sealed record DeployMethod(bool Own, string Text)
{
    public static IReadOnlyList<DeployMethod> All { get; } =
    [
        new(false, "The Deploy tab's pipeline and modes"),
        new(true, "Its own pipeline, queued as it is"),
    ];

    public override string ToString() => Text;
}

/// <summary>
/// One app's "Deployed with" on the Targets page: the method, and with its own pipeline, that entry's card. Made by
/// <see cref="AppDeploysEditor.ChoiceFor"/> for the chosen app, each time the form reads the draft.
/// </summary>
public sealed partial class AppDeployChoice : ObservableObject
{
    private readonly AppDeploysEditor _list;
    private readonly Func<string> _app;
    private readonly bool _ready;

    /// <param name="list">The owner of <c>appDeploys</c>, which writes the change.</param>
    /// <param name="app">The app's name as the draft holds it now (read at each change, never kept).</param>
    /// <param name="entry">The app's first entry, or null.</param>
    /// <param name="count">How many entries name the app.</param>
    internal AppDeployChoice(AppDeploysEditor list, Func<string> app, AppDeployEditor? entry, int count)
    {
        _list = list;
        _app = app;
        Entry = entry;
        Count = count;
        Method = DeployMethod.All[entry is null ? 0 : 1];
        var name = app();
        MoreNote = count > 1
            ? $"appDeploys has {count.ToString(CultureInfo.InvariantCulture)} entries for {name} (other environments); this shows the first: edit the others as JSON. Choosing the Deploy tab's pipeline removes all {count.ToString(CultureInfo.InvariantCulture)}."
            : null;
        _ready = true;
    }

    /// <summary>How many <c>appDeploys</c> entries name the app (the first shows).</summary>
    public int Count { get; }

    public static IReadOnlyList<DeployMethod> Methods => DeployMethod.All;

    /// <summary>The method; a change adds the entry (pipeline to pick) or removes every entry of the app.</summary>
    [ObservableProperty]
    public partial DeployMethod Method { get; set; }

    /// <summary>The entry shown, with its own pipeline, or null.</summary>
    public AppDeployEditor? Entry { get; }

    public bool HasEntry => Entry is not null;

    /// <summary>Further entries for the app (each for other environments), not shown here, or null.</summary>
    public string? MoreNote { get; }

    partial void OnMethodChanged(DeployMethod value)
    {
        if (_ready && value.Own != HasEntry)
        {
            _list.SetOwnPipeline(_app(), value.Own);
        }
    }
}

/// <summary>One app's own-pipeline Deploy (<c>deployments.appDeploys[i]</c>): its pipeline, where, its own Redeploy.</summary>
public sealed partial class AppDeployEditor : ObservableObject, IEnvironmentChoice
{
    private static readonly string[] _known = ["app", "pipeline", "environments", "redeploy"];

    private readonly DeploymentsForm _form;
    private bool _loading;

    internal AppDeployEditor(DeploymentsForm form, int index)
    {
        _form = form;
        Index = index;
        Path = $"deployments.appDeploys[{index.ToString(CultureInfo.InvariantCulture)}]";
        Pipeline = new PickField(form.Lookups?.Pipelines, v => Write(e => DeployEditor.SetNumber(e, "pipeline", v)), "the project's pipelines", idOf: "pipeline");
        Redeploy = new RedeployEditor(form, Path);
    }

    public int Index { get; }

    public string Path { get; }

    /// <summary>The app it is for; a change writes it (the Targets page changes it only by renaming the app).</summary>
    [ObservableProperty]
    public partial string? App { get; set; }

    public PickField Pipeline { get; }

    /// <summary>Whether it has no <c>environments</c>: it deploys wherever the app has a target (what the card offers first).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListsEnvironments))]
    public partial bool EveryEnvironment { get; set; }

    public bool ListsEnvironments => !EveryEnvironment;

    /// <summary>The app's targets' environments (then any the entry names that it has no target on), ticked as listed.</summary>
    public ObservableCollection<ModeEnvironment> Environments { get; } = [];

    /// <summary>Its own Redeploy (off: Redeploy is off for the app's targets it covers).</summary>
    public RedeployEditor Redeploy { get; }

    [ObservableProperty]
    public partial string? AppError { get; private set; }

    [ObservableProperty]
    public partial string? PipelineError { get; private set; }

    [ObservableProperty]
    public partial string? EnvironmentsError { get; private set; }

    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>Lists the environments (all ticked: the same meaning), to untick some.</summary>
    [RelayCommand]
    public void OnlySome() => EveryEnvironment = false;

    /// <summary>Back to every environment the app has a target on (drops the list).</summary>
    [RelayCommand]
    public void Everywhere() => EveryEnvironment = true;

    /// <param name="entry">The entry.</param>
    /// <param name="environments">The environments the app has targets on.</param>
    internal void Load(JsonObject? entry, IReadOnlyList<string> environments)
    {
        _loading = true;
        try
        {
            App = ProfileNodes.Text(entry, "app");
            Pipeline.Load(ProfileNodes.Text(entry, "pipeline"));
            var named = ProfileNodes.Texts(entry, "environments");
            EveryEnvironment = entry is not null && !ProfileNodes.Has(entry, "environments");
            Environments.Clear();
            foreach (var environment in environments.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Environments.Add(new ModeEnvironment(this, environment, EveryEnvironment || named.Contains(environment, StringComparer.OrdinalIgnoreCase), isKnown: true));
            }

            foreach (var other in named.Where(n => !environments.Contains(n, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Environments.Add(new ModeEnvironment(this, other, isIncluded: true, isKnown: false));
            }

            Redeploy.Load(entry);
            var kept = entry?.Select(p => p.Key).Where(k => !_known.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
            KeptNote = kept.Count == 0 ? null : $"Also has {string.Join(", ", kept)}: kept as it is.";
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        AppError = draft.ErrorFor($"{Path}.app") ?? draft.ErrorFor(Path);
        PipelineError = draft.ErrorFor($"{Path}.pipeline");
        EnvironmentsError = draft.ErrorFor($"{Path}.environments")
            ?? (ListsEnvironments && !Environments.Any(e => e.IsIncluded)
                ? "Deploys to no environment: tick one, or deploy everywhere the app has a target."
                : null);
        Redeploy.ShowErrors(draft);
    }

    /// <summary>Writes the ticked environments (an empty list as such: nowhere, never "everywhere").</summary>
    public void WriteEnvironments()
    {
        if (!_loading)
        {
            Write(e => ProfileNodes.Set(e, "environments", Ticked()));
        }
    }

    partial void OnAppChanged(string? value)
    {
        if (value is not null)
        {
            Write(e => ProfileNodes.Set(e, "app", JsonValue.Create(value)));
        }
    }

    partial void OnEveryEnvironmentChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        // Everywhere drops the list; a list starts with every environment ticked (the same meaning until one is unticked).
        _loading = true;
        try
        {
            foreach (var environment in Environments.Where(e => e.IsKnown))
            {
                environment.IsIncluded = !value || environment.IsIncluded;
            }
        }
        finally
        {
            _loading = false;
        }

        Write(e =>
        {
            if (value)
            {
                ProfileNodes.Remove(e, "environments");
            }
            else
            {
                ProfileNodes.Set(e, "environments", Ticked());
            }
        });
    }

    private JsonArray Ticked() => new([.. Environments.Where(x => x.IsIncluded).Select(x => (JsonNode?)JsonValue.Create(x.Name))]);

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.WriteAt(Path, change);
        }
    }
}
