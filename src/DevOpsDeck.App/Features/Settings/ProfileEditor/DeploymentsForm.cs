using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What the Deployments form shows.</summary>
public enum DeploymentsPage
{
    /// <summary>The apps, and per app one slot per environment with its target; the parameter defaults.</summary>
    Targets,

    /// <summary>The Deploy pipeline, its modes and parts.</summary>
    Deploy,

    /// <summary>The Redeploy pipeline, its parameters and parts.</summary>
    Redeploy,
}

/// <summary>
/// Deployments: the deploy targets, laid out as a list of apps (added, renamed, removed, reordered) and, for the app
/// chosen, one slot per environment (in the profile's order) with its target or a way to add one (empty, copied from
/// another environment of the app with the environment's name put in its stage and run tag, or the same as another app's
/// target there); the parameter defaults; and the Deploy and Redeploy pipelines (<see cref="DeployEditor"/>,
/// <see cref="RedeployEditor"/>). Targets are the file's <c>deployments.targets</c> entries: the form groups them by
/// <c>app</c> and never reorders them except to move an app's targets together. No Avalonia types.
/// </summary>
public sealed partial class DeploymentsForm : ProfileSectionForm
{
    private JsonNode? _removed;
    private string? _selected;
    private DeployAppItem? _removing;
    private bool _selecting;

    public DeploymentsForm(ProfileDraft draft, ProfileLookups? lookups = null)
        : base(draft)
    {
        Lookups = lookups;
        ParameterDefaults = new ParameterList(change => WriteAt("deployments", change), "parameterDefaults");
        Deploy = new DeployEditor(this);
        Redeploy = new RedeployEditor(this);
        AppDeploys = new AppDeploysEditor(this);
        Reload();
    }

    public override string Title => "Deployments";

    public override string Key => "deployments";

    public override string Enables =>
        "The Deployments page (with at least one target): what runs on each environment of each app. Deploy, Redeploy and Roll back; with versioning, the work item pane's Environments.";

    /// <summary>The pick lists (pipelines, stages seen), or null without a connection.</summary>
    public ProfileLookups? Lookups { get; }

    /// <summary>Whether the profile has the section.</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetsPage), nameof(IsDeployPage), nameof(IsRedeployPage))]
    public partial DeploymentsPage Page { get; set; }

    public bool IsTargetsPage
    {
        get => Page == DeploymentsPage.Targets;
        set
        {
            if (value)
            {
                Page = DeploymentsPage.Targets;
            }
        }
    }

    public bool IsDeployPage
    {
        get => Page == DeploymentsPage.Deploy;
        set
        {
            if (value)
            {
                Page = DeploymentsPage.Deploy;
            }
        }
    }

    public bool IsRedeployPage
    {
        get => Page == DeploymentsPage.Redeploy;
        set
        {
            if (value)
            {
                Page = DeploymentsPage.Redeploy;
            }
        }
    }

    /// <summary>The apps, in the order their first target comes in the file.</summary>
    public ObservableCollection<DeployAppItem> Apps { get; } = [];

    public bool HasApps => Apps.Count > 0;

    /// <summary>The app whose targets show.</summary>
    [ObservableProperty]
    public partial DeployAppItem? SelectedApp { get; set; }

    /// <summary>The chosen app's slots: one per environment, then any target on an environment the profile does not list.</summary>
    public ObservableCollection<EnvironmentSlot> Slots { get; } = [];

    /// <summary>The environments' names, in promotion order, as the draft has them.</summary>
    public IReadOnlyList<string> EnvironmentNames { get; private set; } = [];

    /// <summary><c>parameterDefaults</c>: a parameter a run left out counts as this value in a target's <c>when</c>.</summary>
    public ParameterList ParameterDefaults { get; }

    /// <summary><c>pipelineParameterDefaults</c>: one block per pipeline with defaults of its own (before the shared ones).</summary>
    public ObservableCollection<PipelineDefaultsEditor> PipelineDefaults { get; } = [];

    /// <summary>Adds defaults for a pipeline (written with pipeline 0, which the draft reports until one is picked).</summary>
    [RelayCommand]
    public void AddPipelineDefaults() => Structural(root =>
        ProfileNodes.EnsureArray(ProfileNodes.EnsureObject(root, Key), "pipelineParameterDefaults")
            .Add((JsonNode)new JsonObject { ["pipeline"] = 0 }));

    internal void RemovePipelineDefaults(int index) => Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, Key) is { } section && ProfileNodes.Array(section, "pipelineParameterDefaults") is { } list && index < list.Count)
        {
            list.RemoveAt(index);
            if (list.Count == 0)
            {
                ProfileNodes.Remove(section, "pipelineParameterDefaults");
            }
        }
    });

    public DeployEditor Deploy { get; }

    public RedeployEditor Redeploy { get; }

    /// <summary><c>appDeploys</c>: apps Deploy queues their own pipeline for, as it is (each shown with its app).</summary>
    public AppDeploysEditor AppDeploys { get; }

    /// <summary>The chosen app's "Deployed with" (the Deploy tab's pipeline, or its own), or null without an app.</summary>
    [ObservableProperty]
    public partial AppDeployChoice? SelectedDeploy { get; private set; }

    /// <summary>Whether any pipeline has defaults of its own (the per-pipeline blocks show; else only a link to add one).</summary>
    public bool HasPipelineDefaults => PipelineDefaults.Count > 0;

    /// <summary>A problem of the section itself (no targets), or null.</summary>
    [ObservableProperty]
    public partial string? SectionError { get; private set; }

    /// <summary>The question while an app is being removed ("Remove web and its 3 targets?"), or null.</summary>
    [ObservableProperty]
    public partial string? RemovalQuestion { get; private set; }

    public override void Opened()
    {
        Lookups?.Pipelines.LoadForForm();
        Lookups?.Stages.LoadForForm();
    }

    /// <summary>Adds an app ("new-app", "new-app-2") with one empty target on the first environment, and chooses it.</summary>
    [RelayCommand]
    public void AddApp()
    {
        var names = Apps.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = "new-app";
        for (var n = 2; names.Contains(name); n++)
        {
            name = $"new-app-{n.ToString(CultureInfo.InvariantCulture)}";
        }

        var environment = EnvironmentNames.Count > 0 ? EnvironmentNames[0] : string.Empty;
        _selected = name;
        Structural(root =>
        {
            var section = ProfileNodes.EnsureObject(root, Key);
            ProfileNodes.EnsureArray(section, "targets").Add((JsonNode)NewTarget(name, environment));
        });
    }

    /// <summary>Chooses the app named <paramref name="name"/> (ignoring case); false when there is none.</summary>
    public bool SelectApp(string name)
    {
        var app = Apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (app is null)
        {
            return false;
        }

        Page = DeploymentsPage.Targets;
        SelectedApp = app;
        return true;
    }

    /// <summary>Removes the app being asked about, with its targets.</summary>
    [RelayCommand]
    public void ConfirmRemoveApp()
    {
        if (_removing is not { } app)
        {
            return;
        }

        _removing = null;
        RemovalQuestion = null;
        var indexes = app.Targets;
        if (string.Equals(_selected, app.Name, StringComparison.OrdinalIgnoreCase))
        {
            _selected = null;
        }

        Structural(root =>
        {
            if (ProfileNodes.At(root, "deployments.targets") is JsonArray targets)
            {
                foreach (var index in indexes.OrderDescending().Where(i => i < targets.Count))
                {
                    targets.RemoveAt(index);
                }
            }

            // Its own-pipeline Deploy goes with it: an entry for an app no target has is a problem.
            AppDeploysEditor.RemoveFor(root, app.WrittenName);
        });
    }

    /// <summary>Keeps the app being asked about.</summary>
    [RelayCommand]
    public void CancelRemoveApp()
    {
        _removing = null;
        RemovalQuestion = null;
    }

    // --- Called by the parts ----------------------------------------------------------------------------------------

    internal void AskRemoveApp(DeployAppItem app)
    {
        _removing = app;
        var targets = app.Targets.Count == 1 ? "its target" : $"its {app.Targets.Count.ToString(CultureInfo.InvariantCulture)} targets";
        RemovalQuestion = Draft.Root is { } root && AppDeploysEditor.EntriesOf(root, app.WrittenName).Any()
            ? $"Remove {Named(app.Name)}, {targets} and its own-pipeline Deploy?"
            : $"Remove {Named(app.Name)} and {targets}?";
    }

    internal void MoveApp(int from, int to)
    {
        if (to < 0 || to >= Apps.Count || from == to)
        {
            return;
        }

        var order = Apps.Select(a => a.Targets).ToList();
        var moving = order[from];
        order.RemoveAt(from);
        order.Insert(to, moving);
        Structural(root =>
        {
            if (ProfileNodes.At(root, "deployments.targets") is not JsonArray targets)
            {
                return;
            }

            // The apps' targets in the new order of apps, each app's together; an entry no app holds stays last.
            var entries = targets.Select(t => t).ToList();
            var placed = order.SelectMany(indexes => indexes).ToHashSet();
            var rebuilt = order.SelectMany(indexes => indexes.Where(i => i < entries.Count).Select(i => entries[i]))
                .Concat(entries.Where((_, i) => !placed.Contains(i)))
                .ToList();
            targets.Clear();
            foreach (var entry in rebuilt)
            {
                targets.Add(entry);
            }
        });
    }

    internal void RenameApp(DeployAppItem app, string name)
    {
        // A name another app has is never written: the two apps' targets would be one app at the next reload. The draft
        // keeps the last name that was unique, and the field says why (typed through, or meant).
        if (Apps.FirstOrDefault(a => !ReferenceEquals(a, app) && string.Equals(a.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } other)
        {
            app.NameError = $"{Named(other.Name.Trim())} is another app's name: its targets and this app's would become one app. Type another name; the profile keeps {Named(app.WrittenName)} until then.";
            return;
        }

        app.NameError = null;
        var before = app.WrittenName;
        app.WrittenName = name;
        if (string.Equals(_selected, app.LoadedName, StringComparison.OrdinalIgnoreCase) || ReferenceEquals(SelectedApp, app))
        {
            _selected = name;
        }

        Change(root =>
        {
            foreach (var index in app.Targets)
            {
                if (ProfileNodes.ObjectAt(root, $"deployments.targets[{index}]") is { } target)
                {
                    ProfileNodes.Set(target, "app", JsonValue.Create(name));
                }
            }

            // The app's own-pipeline Deploy names it too (deployments.appDeploys): it follows the name.
            AppDeploysEditor.Rename(root, before, name);
        });
    }

    /// <summary>Adds a target for the chosen app on <paramref name="slot"/>'s environment, from <paramref name="source"/>.</summary>
    internal void AddTarget(EnvironmentSlot slot, SlotSource source)
    {
        if (SelectedApp is not { } app)
        {
            return;
        }

        Structural(root =>
        {
            var targets = ProfileNodes.EnsureArray(ProfileNodes.EnsureObject(root, Key), "targets");
            var entry = source.From is { } from && from < targets.Count && targets[from] is JsonObject original
                ? Copy(original, app.Name, source.FromEnvironment, slot.Environment)
                : NewTarget(app.Name, slot.Environment);
            Insert(targets, app, entry);
        });
    }

    /// <summary>Copies the target at <paramref name="from"/> to every environment of its app that has none.</summary>
    internal void CopyToEmptySlots(int from, string fromEnvironment)
    {
        if (SelectedApp is not { } app)
        {
            return;
        }

        var empty = Slots.Where(s => s.IsKnown && !s.HasTarget).Select(s => s.Environment).ToList();
        if (empty.Count == 0)
        {
            return;
        }

        Structural(root =>
        {
            if (ProfileNodes.At(root, "deployments.targets") is not JsonArray targets || from >= targets.Count || targets[from] is not JsonObject original)
            {
                return;
            }

            // All after the app's last target, in the environments' order (the app's indexes are those the form read,
            // so the place is worked out once, not again after each insert).
            var at = Place(targets, app);
            foreach (var environment in empty)
            {
                targets.Insert(at++, Copy(original, app.Name, fromEnvironment, environment));
            }
        });
    }

    internal void RemoveTarget(int index) => Structural(root =>
    {
        if (ProfileNodes.At(root, "deployments.targets") is JsonArray targets && index < targets.Count)
        {
            targets.RemoveAt(index);
        }
    });

    /// <summary>Changes the object at <paramref name="path"/>, unless the form is filling itself.</summary>
    internal void WriteAt(string path, Action<JsonObject> change) => Change(root =>
    {
        if (ProfileNodes.ObjectAt(root, path) is { } node)
        {
            change(node);
        }
    });

    /// <summary>Changes the tree in a way that changes the form's shape (a row added or removed), then reads it again.</summary>
    internal void Structural(Action<JsonObject> change)
    {
        if (!IsLoading && Draft.Edit(this, change))
        {
            Reload();
        }
    }

    /// <summary>Whether the form is filling itself from the draft (its parts then write nothing).</summary>
    internal bool IsFilling => IsLoading;

    /// <summary>
    /// <paramref name="text"/> with every whole-token <paramref name="from"/> (delimited by the start, the end or a character
    /// that is not a letter or digit) replaced by <paramref name="to"/> in the case form found, in one pass
    /// (<c>deploy_test</c> → <c>deploy_prod</c>, <c>Test</c> → <c>Prod</c>, <c>TEST</c> → <c>PROD</c>); <c>develop</c> keeps
    /// its <c>dev</c>. Unchanged when it holds none.
    /// </summary>
    public static string ReplaceEnvironment(string text, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(to);
        from = from?.Trim() ?? string.Empty;
        to = to.Trim();
        if (from.Length == 0 || string.Equals(from, to, StringComparison.Ordinal))
        {
            return text;
        }

        // One pass, left to right: what is written is never looked at again, so Prod to Preprod or Dev to Prod cannot
        // chain. A match is the name as a whole token (deploy_test, test-api, TEST), never part of a word (develop, latest).
        var result = new System.Text.StringBuilder(text.Length);
        var at = 0;
        while (at < text.Length)
        {
            var found = text.IndexOf(from, at, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            var end = found + from.Length;
            if (IsWordChar(text, found - 1) || IsWordChar(text, end))
            {
                result.Append(text, at, found + 1 - at);
                at = found + 1;
                continue;
            }

            result.Append(text, at, found - at).Append(InCaseOf(text.Substring(found, from.Length), from, to));
            at = end;
        }

        return result.Append(text, at, text.Length - at).ToString();
    }

    private static bool IsWordChar(string text, int index) => index >= 0 && index < text.Length && char.IsLetterOrDigit(text[index]);

    // The new name in the case form the old was found in: as written, all lower, all upper, else as the profile writes it.
    private static string InCaseOf(string found, string from, string to) =>
        string.Equals(found, from, StringComparison.Ordinal) ? to
        : string.Equals(found, found.ToLowerInvariant(), StringComparison.Ordinal) ? to.ToLowerInvariant()
        : string.Equals(found, found.ToUpperInvariant(), StringComparison.Ordinal) ? to.ToUpperInvariant()
        : to;

    // --- Loading ----------------------------------------------------------------------------------------------------

    protected override void Load(JsonObject? root)
    {
        var section = root is null ? null : ProfileNodes.Object(root, Key);
        IsOn = section is not null;
        EnvironmentNames = root is null
            ? []
            : [.. (ProfileNodes.Array(root, "environments") ?? []).OfType<JsonObject>().Select(e => ProfileNodes.Text(e, "name")).Where(n => n.Trim().Length > 0)];
        OnPropertyChanged(nameof(EnvironmentNames));
        var groups = new List<(string Name, List<int> Targets)>();
        if (section is not null && ProfileNodes.Array(section, "targets") is { } targets)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var app = targets[i] is JsonObject target ? ProfileNodes.Text(target, "app") : string.Empty;
                var group = groups.FindIndex(g => string.Equals(g.Name, app, StringComparison.OrdinalIgnoreCase));
                if (group < 0)
                {
                    groups.Add((app, [i]));
                }
                else
                {
                    groups[group].Targets.Add(i);
                }
            }
        }

        Apps.Clear();
        for (var i = 0; i < groups.Count; i++)
        {
            var environments = groups[i].Targets
                .Select(t => ProfileNodes.Text(ProfileNodes.ObjectAt(root!, $"deployments.targets[{t}]"), "environment"))
                .ToList();
            Apps.Add(new DeployAppItem(this, groups[i].Name, groups[i].Targets, environments, i, groups.Count));
        }

        OnPropertyChanged(nameof(HasApps));
        _selecting = true;
        try
        {
            SelectedApp = Apps.FirstOrDefault(a => string.Equals(a.Name, _selected, StringComparison.OrdinalIgnoreCase)) ?? Apps.FirstOrDefault();
        }
        finally
        {
            _selecting = false;
        }

        _selected = SelectedApp?.Name;
        MarkSelected();
        BuildSlots(root);
        ParameterDefaults.Load(section);
        PipelineDefaults.Clear();
        var defaults = section is null ? null : ProfileNodes.Array(section, "pipelineParameterDefaults");
        for (var i = 0; i < (defaults?.Count ?? 0); i++)
        {
            var block = new PipelineDefaultsEditor(this, i);
            block.Load(defaults![i] as JsonObject);
            PipelineDefaults.Add(block);
        }

        Deploy.Load(section, EnvironmentNames, root);
        Redeploy.Load(section);
        OnPropertyChanged(nameof(HasPipelineDefaults));
        AppDeploys.Load(section, Apps
            .GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.SelectMany(a => a.Environments)], StringComparer.OrdinalIgnoreCase));
        SelectedDeploy = SelectedApp is { } chosen ? AppDeploys.ChoiceFor(chosen) : null;
        if (_removing is not null)
        {
            CancelRemoveApp();
        }
    }

    protected override void ShowErrors()
    {
        SectionError = Draft.ErrorFor(Key) ?? Draft.ErrorFor("deployments.targets");
        foreach (var app in Apps)
        {
            app.HasProblem = app.Targets.Any(i => Draft.FirstUnder($"deployments.targets[{i}]") is not null)
                || AppDeploys.HasProblemFor(app.WrittenName, Draft);
        }

        foreach (var slot in Slots)
        {
            slot.Target?.ShowErrors(Draft);
        }

        ParameterDefaults.Error = Draft.ErrorFor("deployments.parameterDefaults");
        foreach (var block in PipelineDefaults)
        {
            block.ShowErrors(Draft);
        }

        Deploy.ShowErrors(Draft);
        Redeploy.ShowErrors(Draft);
        AppDeploys.ShowErrors(Draft);
    }

    partial void OnSelectedAppChanged(DeployAppItem? value)
    {
        if (_selecting || IsLoading)
        {
            return;
        }

        _selected = value?.Name;
        MarkSelected();
        BuildSlots(Draft.Root);
        SelectedDeploy = value is null ? null : AppDeploys.ChoiceFor(value);
        ShowErrors();
    }

    /// <summary>Shows the Targets, Deploy or Redeploy page.</summary>
    [RelayCommand]
    public void ShowPage(DeploymentsPage page) => Page = page;

    private void MarkSelected()
    {
        foreach (var app in Apps)
        {
            app.IsSelected = ReferenceEquals(app, SelectedApp);
        }
    }

    partial void OnIsOnChanged(bool value)
    {
        if (IsLoading)
        {
            return;
        }

        Structural(root =>
        {
            if (value)
            {
                var section = _removed ?? new JsonObject { ["targets"] = new JsonArray() };
                _removed = null;
                ProfileNodes.Set(root, Key, section);
            }
            else if (ProfileNodes.Get(root, Key) is { } existing)
            {
                ProfileNodes.Remove(root, Key);
                _removed = existing;
            }
        });
    }

    private void BuildSlots(JsonObject? root)
    {
        Slots.Clear();
        if (root is null || SelectedApp is not { } app)
        {
            return;
        }

        var left = app.Targets.ToList();
        var others = Apps.Where(a => !ReferenceEquals(a, app)).ToList();
        string EnvironmentOf(int index) => ProfileNodes.Text(ProfileNodes.ObjectAt(root, $"deployments.targets[{index}]"), "environment");
        foreach (var environment in EnvironmentNames)
        {
            var matching = left.Where(i => string.Equals(EnvironmentOf(i).Trim(), environment.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            left.RemoveAll(matching.Contains);
            if (matching.Count == 0)
            {
                var sources = new List<SlotSource> { new("An empty target", null, null) };
                foreach (var index in app.Targets.Where(i => EnvironmentNames.Any(n => string.Equals(n, EnvironmentOf(i), StringComparison.OrdinalIgnoreCase))))
                {
                    sources.Add(new($"Copy from {EnvironmentOf(index)}", index, EnvironmentOf(index)));
                }

                foreach (var other in others)
                {
                    var theirs = other.Targets.FirstOrDefault(i => string.Equals(EnvironmentOf(i).Trim(), environment.Trim(), StringComparison.OrdinalIgnoreCase), -1);
                    if (theirs >= 0)
                    {
                        sources.Add(new($"Same as {Named(other.Name)}", theirs, environment));
                    }
                }

                Slots.Add(new EnvironmentSlot(this, environment, isKnown: true, null, sources));
                continue;
            }

            foreach (var index in matching)
            {
                Slots.Add(Filled(root, environment, isKnown: true, index));
            }
        }

        foreach (var index in left)
        {
            Slots.Add(Filled(root, EnvironmentOf(index), isKnown: false, index));
        }

        foreach (var slot in Slots)
        {
            slot.Target?.SetCanCopy(Slots.Any(s => s.IsKnown && !s.HasTarget));
        }
    }

    private EnvironmentSlot Filled(JsonObject root, string environment, bool isKnown, int index)
    {
        var slot = new EnvironmentSlot(this, environment, isKnown, index, []);
        slot.Target!.Load(ProfileNodes.ObjectAt(root, $"deployments.targets[{index}]"));
        return slot;
    }

    private static JsonObject NewTarget(string app, string environment) => new()
    {
        ["app"] = app,
        ["environment"] = environment,
        ["pipelines"] = new JsonArray(),
        ["stage"] = string.Empty,
    };

    private static JsonObject Copy(JsonObject original, string app, string? fromEnvironment, string toEnvironment)
    {
        var copy = (JsonObject)original.DeepClone();
        ProfileNodes.Set(copy, "app", JsonValue.Create(app));
        ProfileNodes.Set(copy, "environment", JsonValue.Create(toEnvironment));
        if (fromEnvironment is { } from)
        {
            foreach (var property in new[] { "stage", "runTag" })
            {
                if (ProfileNodes.Get(copy, property) is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    ProfileNodes.Set(copy, property, JsonValue.Create(ReplaceEnvironment(text, from, toEnvironment)));
                }
            }
        }

        return copy;
    }

    // After the app's last target, so an app's targets stay together; last when the app has none.
    private static void Insert(JsonArray targets, DeployAppItem app, JsonObject entry) => targets.Insert(Place(targets, app), entry);

    private static int Place(JsonArray targets, DeployAppItem app) =>
        Math.Min(app.Targets.Where(i => i < targets.Count).DefaultIfEmpty(targets.Count - 1).Max() + 1, targets.Count);

    private static string Named(string app) => string.IsNullOrWhiteSpace(app) ? "the app without a name" : app;
}

/// <summary>One app in the Deployments form's list: its name (renamed in every target of it) and its targets.</summary>
public sealed partial class DeployAppItem : ObservableObject
{
    private readonly DeploymentsForm _form;
    private readonly bool _ready;

    internal DeployAppItem(DeploymentsForm form, string name, IReadOnlyList<int> targets, IReadOnlyList<string> environments, int index, int count)
    {
        _form = form;
        LoadedName = name;
        WrittenName = name;
        Name = name;
        Targets = targets;
        Environments = environments;
        Index = index;
        Count = count;
        Summary = targets.Count == 1
            ? $"1 target: {environments[0]}"
            : $"{targets.Count.ToString(CultureInfo.InvariantCulture)} targets: {string.Join(", ", environments)}";
        _ready = true;
    }

    /// <summary>The name as the draft had it when the form read it.</summary>
    public string LoadedName { get; }

    /// <summary>The name the draft holds now (the last one typed that no other app has).</summary>
    public string WrittenName { get; internal set; }

    /// <summary>Why the name typed is not written (another app has it), or null.</summary>
    [ObservableProperty]
    public partial string? NameError { get; internal set; }

    /// <summary>The app's name; a change renames it in every target of the app.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The indexes of its targets in <c>deployments.targets</c>.</summary>
    public IReadOnlyList<int> Targets { get; }

    /// <summary>Its targets' environments, in the file's order.</summary>
    public IReadOnlyList<string> Environments { get; }

    /// <summary>"3 targets: Test, Prod, Demo".</summary>
    public string Summary { get; }

    public int Index { get; }

    public int Count { get; }

    public bool CanMoveUp => Index > 0;

    public bool CanMoveDown => Index < Count - 1;

    /// <summary>Whether it is the app whose targets show.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>Whether a target of it has a problem.</summary>
    [ObservableProperty]
    public partial bool HasProblem { get; internal set; }

    /// <summary>The name shown in the list ("(no name)" while empty).</summary>
    public string Shown => string.IsNullOrWhiteSpace(Name) ? "(no name)" : Name;

    [RelayCommand]
    public void MoveUp() => _form.MoveApp(Index, Index - 1);

    [RelayCommand]
    public void MoveDown() => _form.MoveApp(Index, Index + 1);

    [RelayCommand]
    public void Remove() => _form.AskRemoveApp(this);

    [RelayCommand]
    public void Select() => _form.SelectedApp = this;

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(Shown));
        if (_ready)
        {
            _form.RenameApp(this, value);
        }
    }
}

/// <summary>Where a new target starts from: empty, or a copy of another target.</summary>
/// <param name="Label">The choice in words ("Copy from Test", "Same as web").</param>
/// <param name="From">The index of the target copied, or null for an empty one.</param>
/// <param name="FromEnvironment">The copied target's environment, whose name is replaced in its stage and run tag.</param>
public sealed record SlotSource(string Label, int? From, string? FromEnvironment)
{
    public override string ToString() => Label;
}

/// <summary>One environment of the chosen app: its target, or a way to add one.</summary>
public sealed partial class EnvironmentSlot : ObservableObject
{
    private readonly DeploymentsForm _form;

    internal EnvironmentSlot(DeploymentsForm form, string environment, bool isKnown, int? target, IReadOnlyList<SlotSource> sources)
    {
        _form = form;
        Environment = environment;
        IsKnown = isKnown;
        Sources = sources;
        SelectedSource = sources.Count > 1 ? sources[1] : sources.Count == 1 ? sources[0] : null;
        Target = target is { } index ? new DeployTargetEditor(form, index, environment) : null;
    }

    public string Environment { get; }

    /// <summary>Whether <c>environments</c> lists it (else the target names an environment the profile does not have).</summary>
    public bool IsKnown { get; }

    public string Title => IsKnown
        ? Environment
        : string.IsNullOrWhiteSpace(Environment) ? "No environment" : $"{Environment} (not in environments)";

    public DeployTargetEditor? Target { get; }

    public bool HasTarget => Target is not null;

    public bool IsEmpty => Target is null;

    /// <summary>Where a new target can start from (empty, a copy of another environment's, the same as another app's).</summary>
    public IReadOnlyList<SlotSource> Sources { get; }

    [ObservableProperty]
    public partial SlotSource? SelectedSource { get; set; }

    /// <summary>"No target on Demo".</summary>
    public string EmptyText => $"No target on {Environment}: the Deployments page leaves this app out there.";

    [RelayCommand]
    public void AddTarget() => _form.AddTarget(this, SelectedSource ?? Sources[0]);
}

/// <summary>A choice of a target's <c>source</c>.</summary>
public sealed record SourceOption(string? Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A choice of a target's <c>rollback</c>.</summary>
public sealed record RollbackOption(bool? Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// One deploy target (<c>deployments.targets[i]</c>): its pipelines (pick list: name shown, id stored), stage (pick list of
/// the stages seen in those pipelines' runs), run tag, source, <c>when</c>, runs and rollback; any other property is kept
/// and named. Each field writes the draft as it is typed.
/// </summary>
public sealed partial class DeployTargetEditor : ObservableObject
{
    private static readonly string[] _known = ["app", "environment", "pipelines", "stage", "runTag", "source", "when", "runs", "rollback"];
    private static readonly string[] _fieldsShown = ["pipelines", "stage", "runTag", "runs", "when"];

    private readonly DeploymentsForm _form;
    private bool _loading;

    internal DeployTargetEditor(DeploymentsForm form, int index, string environment)
    {
        _form = form;
        Index = index;
        Environment = environment;
        Path = $"deployments.targets[{index.ToString(CultureInfo.InvariantCulture)}]";
        Stage = new PickField(form.Lookups?.Stages, v => Write(t => ProfileNodes.SetText(t, "stage", v.Trim(), removeWhenEmpty: false)), "the stages seen in these pipelines' runs");
        When = new WhenEditor(form, Path);
    }

    public static IReadOnlyList<SourceOption> SourceOptions { get; } =
    [
        new(null, "Version tags (the default)"),
        new("branch", "A branch (an integration environment)"),
    ];

    public static IReadOnlyList<RollbackOption> RollbackOptions { get; } =
    [
        new(null, "Offered unless another target shares its stage (the default)"),
        new(true, "Always offered"),
        new(false, "Never offered"),
    ];

    public int Index { get; }

    public string Environment { get; }

    /// <summary>Its path in the file, for the draft's problems.</summary>
    public string Path { get; }

    /// <summary>Its pipelines: the deploy pipeline and, optionally, the redeploy one.</summary>
    public ObservableCollection<PipelineEntry> Pipelines { get; } = [];

    public PickField Stage { get; }

    [ObservableProperty]
    public partial string RunTag { get; set; } = string.Empty;

    [ObservableProperty]
    public partial SourceOption Source { get; set; } = SourceOptions[0];

    /// <summary>Parameters a run must have had for it to count: groups, any of which ("or"), each in full ("and").</summary>
    public WhenEditor When { get; }

    [ObservableProperty]
    public partial string Runs { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RollbackOption Rollback { get; set; } = RollbackOptions[0];

    /// <summary>Properties the form does not know, kept as they are, or null.</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>Whether another environment of the app has no target (Copy to them is offered).</summary>
    [ObservableProperty]
    public partial bool CanCopyToEmpty { get; private set; }

    [ObservableProperty]
    public partial string? PipelinesError { get; private set; }

    [ObservableProperty]
    public partial string? StageError { get; private set; }

    [ObservableProperty]
    public partial string? RunTagError { get; private set; }

    [ObservableProperty]
    public partial string? RunsError { get; private set; }

    /// <summary>A problem of the target that is not one field's (its app, its environment, a second target), or null.</summary>
    [ObservableProperty]
    public partial string? RowError { get; private set; }

    [RelayCommand]
    public void AddPipeline()
    {
        Pipelines.Add(new PipelineEntry(this, string.Empty));
    }

    [RelayCommand]
    public void Remove() => _form.RemoveTarget(Index);

    [RelayCommand]
    public void CopyToEmpty() => _form.CopyToEmptySlots(Index, Environment);

    internal void SetCanCopy(bool value) => CanCopyToEmpty = value;

    internal void Load(JsonObject? target)
    {
        _loading = true;
        try
        {
            Pipelines.Clear();
            foreach (var id in ProfileNodes.Texts(target, "pipelines"))
            {
                Pipelines.Add(new PipelineEntry(this, id));
            }

            if (Pipelines.Count == 0)
            {
                Pipelines.Add(new PipelineEntry(this, string.Empty));
            }

            Stage.Load(ProfileNodes.Text(target, "stage"));
            RunTag = ProfileNodes.Text(target, "runTag");
            var source = ProfileNodes.Text(target, "source");
            Source = SourceOptions.FirstOrDefault(o => string.Equals(o.Value, source, StringComparison.OrdinalIgnoreCase)) ?? SourceOptions[0];
            When.Load(target);
            Runs = ProfileNodes.Text(target, "runs");
            var rollback = target is not null && ProfileNodes.Has(target, "rollback") ? (bool?)ProfileNodes.Flag(target, "rollback") : null;
            Rollback = RollbackOptions.First(o => o.Value == rollback);
            var kept = target?.Select(p => p.Key).Where(k => !_known.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
            KeptNote = kept.Count == 0 ? null : $"Also has {string.Join(", ", kept)}: kept as it is; Edit as JSON changes it.";
        }
        finally
        {
            _loading = false;
        }

        ScopeStages();
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        PipelinesError = draft.ErrorFor($"{Path}.pipelines");
        StageError = draft.ErrorFor($"{Path}.stage");
        RunTagError = draft.ErrorFor($"{Path}.runTag");
        // Text where a number belongs fails the whole file's reading (one problem with no path), so it is said here too.
        RunsError = draft.ErrorFor($"{Path}.runs")
            ?? (Runs.Trim().Length > 0 && !int.TryParse(Runs.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? "Runs is a whole number (how many runs to read)." : null);
        When.ShowErrors(draft);
        RowError = draft.ErrorFor($"{Path}.app") ?? draft.ErrorFor($"{Path}.environment") ?? draft.ErrorFor(Path)
            ?? draft.Problems.FirstOrDefault(p => p.Path.StartsWith(Path + ".", StringComparison.OrdinalIgnoreCase)
                && !_fieldsShown.Any(k => p.Path.StartsWith($"{Path}.{k}", StringComparison.OrdinalIgnoreCase)))?.Message;
    }

    internal void WritePipelines()
    {
        ScopeStages();
        Write(t =>
        {
            var array = new JsonArray();
            foreach (var entry in Pipelines)
            {
                if (ProfileNodes.Number(entry.Field.Value) is { } id)
                {
                    array.Add(id);
                }
            }

            ProfileNodes.Set(t, "pipelines", array);
        });
    }

    internal void RemovePipeline(PipelineEntry entry)
    {
        Pipelines.Remove(entry);
        if (Pipelines.Count == 0)
        {
            Pipelines.Add(new PipelineEntry(this, string.Empty));
        }

        WritePipelines();
    }

    internal PickList? PipelineList => _form.Lookups?.Pipelines;

    partial void OnRunTagChanged(string value) => Write(t => ProfileNodes.SetText(t, "runTag", value.Trim(), removeWhenEmpty: true));

    partial void OnSourceChanged(SourceOption value) => Write(t =>
    {
        if (value.Value is { } source)
        {
            ProfileNodes.Set(t, "source", JsonValue.Create(source));
        }
        else if (ProfileNodes.Has(t, "source"))
        {
            // Tags, as written before ("tag") or left out.
            ProfileNodes.Set(t, "source", JsonValue.Create("tag"));
        }
    });

    partial void OnRunsChanged(string value) => Write(t =>
    {
        if (ProfileNodes.Number(value) is { } runs)
        {
            ProfileNodes.Set(t, "runs", runs);
        }
        else
        {
            ProfileNodes.Remove(t, "runs");
        }
    });

    partial void OnRollbackChanged(RollbackOption value) => Write(t =>
    {
        if (value.Value is { } rollback)
        {
            ProfileNodes.Set(t, "rollback", JsonValue.Create(rollback));
        }
        else
        {
            ProfileNodes.Remove(t, "rollback");
        }
    });

    private void ScopeStages()
    {
        var ids = Pipelines.Select(p => p.Field.Value.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        Stage.SetScope(o => o.Scope is { } scope && ids.Contains(scope));
    }

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.WriteAt(Path, change);
        }
    }
}

/// <summary>One pipeline of a target: a pick of the project's pipelines (name shown, id stored).</summary>
public sealed partial class PipelineEntry : ObservableObject
{
    private readonly DeployTargetEditor _target;

    internal PipelineEntry(DeployTargetEditor target, string id)
    {
        _target = target;
        Field = new PickField(target.PipelineList, _ => target.WritePipelines(), "the project's pipelines", idOf: "pipeline");
        Field.Load(id);
    }

    public PickField Field { get; }

    [RelayCommand]
    public void Remove() => _target.RemovePipeline(this);
}

/// <summary>
/// One pipeline's own parameter defaults (<c>deployments.pipelineParameterDefaults[i]</c>): the pipeline (pick list: name
/// shown, id stored) and its defaults as rows. A run of that pipeline takes them before the shared defaults.
/// </summary>
public sealed partial class PipelineDefaultsEditor : ObservableObject
{
    private readonly DeploymentsForm _form;
    private bool _loading;

    internal PipelineDefaultsEditor(DeploymentsForm form, int index)
    {
        _form = form;
        Index = index;
        Path = $"deployments.pipelineParameterDefaults[{index.ToString(CultureInfo.InvariantCulture)}]";
        Pipeline = new PickField(form.Lookups?.Pipelines, v => Write(e => DeployEditor.SetNumber(e, "pipeline", v)), "the project's pipelines", idOf: "pipeline");
        Parameters = new ParameterList(change => form.WriteAt(Path, change), "parameters");
    }

    public int Index { get; }

    public string Path { get; }

    public PickField Pipeline { get; }

    public ParameterList Parameters { get; }

    [ObservableProperty]
    public partial string? PipelineError { get; private set; }

    [RelayCommand]
    public void Remove() => _form.RemovePipelineDefaults(Index);

    internal void Load(JsonObject? entry)
    {
        _loading = true;
        try
        {
            Pipeline.Load(ProfileNodes.Text(entry, "pipeline"));
            Parameters.Load(entry);
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        PipelineError = draft.ErrorFor($"{Path}.pipeline") ?? draft.ErrorFor(Path);
        Parameters.Error = draft.ErrorFor($"{Path}.parameters");
    }

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.WriteAt(Path, change);
        }
    }
}
