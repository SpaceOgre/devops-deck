using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// A section's form in Settings › Team profile: it shows the draft's tree and changes it (<see cref="ProfileDraft.Edit"/>), and
/// puts each problem the draft has by its field. It reads the tree again after a change made elsewhere (the JSON view,
/// another form, Discard), never after its own, so the box being typed in keeps its text and caret.
/// </summary>
public abstract partial class ProfileSectionForm : ObservableObject, IDisposable
{
    private bool _loading;

    protected ProfileSectionForm(ProfileDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Draft = draft;
        draft.Changed += OnDraftChanged;
    }

    public ProfileDraft Draft { get; }

    /// <summary>The section's title (<c>Environments</c>).</summary>
    public abstract string Title { get; }

    /// <summary>The section's property in the file (<c>environments</c>).</summary>
    public abstract string Key { get; }

    /// <summary>What the section switches on, in a line.</summary>
    public abstract string Enables { get; }

    /// <summary>Whether the form can be used: the draft's text reads as a JSON object.</summary>
    public bool IsAvailable => !Draft.IsUnreadable;

    /// <summary>Why the form cannot be used, or null.</summary>
    public string? UnavailableReason => Draft.IsUnreadable
        ? $"The JSON does not read ({Draft.FirstProblem?.Message}). Fix it in Edit as JSON to use this form."
        : null;

    /// <summary>Whether the form is filling itself from the tree (its setters then write nothing).</summary>
    protected bool IsLoading => _loading;

    /// <summary>Reads the section from the draft's tree into the form.</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            Load(Draft.Root);
        }
        finally
        {
            _loading = false;
        }

        ShowErrors();
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(UnavailableReason));
    }

    public virtual void Dispose()
    {
        Draft.Changed -= OnDraftChanged;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The form was opened: it starts reading the pick lists it needs (each once per session), never before a form that
    /// needs one opens.
    /// </summary>
    public virtual void Opened()
    {
    }

    /// <summary>Fills the form from <paramref name="root"/> (null: the text does not read).</summary>
    protected abstract void Load(JsonObject? root);

    /// <summary>Puts the draft's problems by the fields.</summary>
    protected abstract void ShowErrors();

    /// <summary>Changes the tree, unless the form is filling itself.</summary>
    protected void Change(Action<JsonObject> change)
    {
        if (!_loading)
        {
            Draft.Edit(this, change);
        }
    }

    private void OnDraftChanged(object? sender, ProfileDraftChange change)
    {
        if (ReferenceEquals(change.Sender, this))
        {
            ShowErrors();
            OnPropertyChanged(nameof(IsAvailable));
            return;
        }

        Reload();
    }
}

/// <summary>Environments: one row each (name, colour, work item field, production), added, removed and moved.</summary>
public sealed partial class EnvironmentsForm : ProfileSectionForm
{
    private int? _removing;

    public EnvironmentsForm(ProfileDraft draft, ProfileLookups? lookups = null)
        : base(draft)
    {
        Lookups = lookups;
        Reload();
    }

    /// <summary>The pick lists (the work item fields), or null without a connection.</summary>
    public ProfileLookups? Lookups { get; }

    /// <summary>
    /// The question while an environment that deploy settings name is being removed ("Test is used by 3 targets and 1
    /// deploy mode."), or null.
    /// </summary>
    [ObservableProperty]
    public partial string? RemovalQuestion { get; private set; }

    /// <summary>The button that removes it with what uses it ("Remove Test and its 3 targets").</summary>
    [ObservableProperty]
    public partial string? RemovalConfirmText { get; private set; }

    public override void Opened() => Lookups?.WorkItemFields.LoadForForm();

    /// <summary>
    /// Removes the environment being asked about, and with it every target on it, its entries in deploy modes and
    /// <c>release.productionEnvironment</c> when it names it: one change.
    /// </summary>
    [RelayCommand]
    public void ConfirmRemoval()
    {
        if (_removing is not { } index)
        {
            return;
        }

        CancelRemoval();
        if (Draft.Edit(this, root =>
            {
                if (ProfileNodes.Array(root, Key) is not { } array || index >= array.Count)
                {
                    return;
                }

                EnvironmentReferences.Remove(root, Draft.Renames.ReferencesOf(root, index));
                array.RemoveAt(index);
                Draft.Renames.Removed(index);
                if (array.Count == 0)
                {
                    ProfileNodes.Remove(root, Key);
                }
            }))
        {
            Reload();
        }
    }

    /// <summary>Keeps the environment being asked about.</summary>
    [RelayCommand]
    public void CancelRemoval()
    {
        _removing = null;
        RemovalQuestion = null;
        RemovalConfirmText = null;
    }

    public override string Title => "Environments";

    public override string Key => "environments";

    public override string Enables =>
        "Their order and colours on the Deployments and Releases pages, the work item rows' environment badges (with a work item field), and the deploy dialogs' stricter check on production.";

    /// <summary>The rows, in promotion order.</summary>
    public ObservableCollection<EnvironmentRow> Rows { get; } = [];

    /// <summary>Whether the section has no environment yet.</summary>
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>A problem of the section itself (not of one row), or null.</summary>
    [ObservableProperty]
    public partial string? SectionError { get; private set; }

    /// <summary>Adds an environment last, named so it is not a repeat ("New environment", "New environment 2").</summary>
    [RelayCommand]
    public void Add()
    {
        var names = Rows.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = "New environment";
        for (var n = 2; names.Contains(name); n++)
        {
            name = $"New environment {n}";
        }

        if (Draft.Edit(this, root => ProfileNodes.EnsureArray(root, Key).Add((JsonNode)new JsonObject { ["name"] = name })))
        {
            Reload();
        }
    }

    /// <summary>
    /// Removes the environment at <paramref name="index"/>, or, when deploy settings name it, asks first what to do with
    /// them (<see cref="RemovalQuestion"/>: remove them too, or cancel).
    /// </summary>
    internal void AskRemove(int index)
    {
        var name = index < Rows.Count ? Rows[index].Name : string.Empty;
        var references = Draft.Renames.ReferencesOf(Draft.Root, index);
        if (references.Count == 0)
        {
            Remove(index);
            return;
        }

        _removing = index;
        var what = EnvironmentReferences.Describe(references);
        var emptied = ModesLeftEmpty(Draft.Root, references);
        var nowhere = emptied.Count switch
        {
            0 => string.Empty,
            1 => $" The {emptied[0]} mode deploys only to {name}: it is then kept with no environment, and Deploy offers it nowhere until one is ticked.",
            _ => $" The {WordText.Join(emptied)} modes deploy only to {name}: they are then kept with no environment, and Deploy offers them nowhere until one is ticked.",
        };
        var gone = EnvironmentReferences.AppsLeftWithoutTargets(Draft.Root, references)
            .Where(a => Draft.Root is { } root && AppDeploysEditor.EntriesOf(root, a).Any())
            .ToList();
        var apps = AppDeploysLeftEmpty(Draft.Root, references).Where(a => !gone.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        nowhere += apps.Count switch
        {
            0 => string.Empty,
            1 => $" {apps[0]}'s own pipeline deploys only to {name}: it is then kept with no environment, and Deploy queues it nowhere until one is ticked.",
            _ => $" The own pipelines of {WordText.Join(apps)} deploy only to {name}: they are then kept with no environment, and Deploy queues them nowhere until one is ticked.",
        };
        nowhere += gone.Count switch
        {
            0 => string.Empty,
            1 => $" {gone[0]} has no other target: its own-pipeline Deploy goes too.",
            _ => $" {WordText.Join(gone)} have no other target: their own-pipeline Deploys go too.",
        };
        RemovalQuestion = $"{name} is used by {what}. Removing it removes {(references.Count == 1 ? "that" : "them")} too: those targets go, and the deploy modes no longer deploy to it.{nowhere}";
        RemovalConfirmText = $"Remove {name} and {what}";
    }

    /// <summary>
    /// Renames the environment at <paramref name="index"/> to <paramref name="name"/>, and the places that are its own
    /// (targets, deploy modes, the production environment) with it once the name is unique (<see cref="EnvironmentRenames"/>).
    /// </summary>
    internal void Rename(int index, string name) => Change(root => Draft.Renames.Rename(root, index, name));

    // The names of the deploy modes whose every environment is among references: removing it leaves them an empty list.
    private static List<string> ModesLeftEmpty(JsonObject? root, IReadOnlyList<EnvironmentReference> references)
    {
        var names = new List<string>();
        foreach (var group in references.Where(r => r.Kind == EnvironmentReferenceKind.DeployMode).GroupBy(r => r.Index))
        {
            if (root is not null && ProfileNodes.ObjectAt(root, $"deployments.deploy.modes[{group.Key}]") is { } mode
                && ProfileNodes.Array(mode, "environments") is { } environments && environments.Count == group.Count())
            {
                var name = ProfileNodes.Text(mode, "name");
                names.Add(string.IsNullOrWhiteSpace(name) ? $"#{group.Key + 1}" : name);
            }
        }

        return names;
    }

    // The apps whose own-pipeline Deploy lists only environments among references: removing it leaves them an empty list.
    private static List<string> AppDeploysLeftEmpty(JsonObject? root, IReadOnlyList<EnvironmentReference> references)
    {
        var names = new List<string>();
        foreach (var group in references.Where(r => r.Kind == EnvironmentReferenceKind.AppDeploy).GroupBy(r => r.Index))
        {
            if (root is not null && ProfileNodes.ObjectAt(root, $"deployments.appDeploys[{group.Key}]") is { } entry
                && ProfileNodes.Array(entry, "environments") is { } environments && environments.Count == group.Count())
            {
                var name = ProfileNodes.Text(entry, "app");
                names.Add(string.IsNullOrWhiteSpace(name) ? $"#{group.Key + 1}" : name);
            }
        }

        return names;
    }

    internal void Remove(int index)
    {
        if (Draft.Edit(this, root =>
            {
                if (ProfileNodes.Array(root, Key) is { } array && index < array.Count)
                {
                    array.RemoveAt(index);
                    Draft.Renames.Removed(index);
                    if (array.Count == 0)
                    {
                        ProfileNodes.Remove(root, Key);
                    }
                }
            }))
        {
            Reload();
        }
    }

    internal void Move(int from, int to)
    {
        if (to < 0 || to >= Rows.Count)
        {
            return;
        }

        if (Draft.Edit(this, root =>
            {
                if (ProfileNodes.Array(root, Key) is { } array && from >= 0 && from < array.Count)
                {
                    ProfileNodes.Move(array, from, to);
                    Draft.Renames.Moved(from, to);
                }
            }))
        {
            Reload();
        }
    }

    internal void ChangeRow(int index, Action<JsonObject> change) => Change(root =>
    {
        if (ProfileNodes.Array(root, Key) is { } array && index < array.Count && array[index] is JsonObject entry)
        {
            change(entry);
        }
    });

    protected override void Load(JsonObject? root)
    {
        var entries = root is null ? null : ProfileNodes.Array(root, Key);
        var count = entries?.Count ?? 0;
        while (Rows.Count > count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        for (var i = 0; i < count; i++)
        {
            var entry = entries![i] as JsonObject;
            if (i >= Rows.Count)
            {
                Rows.Add(new EnvironmentRow(this, i));
            }

            Rows[i].Load(entry, i, count);
        }

        OnPropertyChanged(nameof(IsEmpty));
        CancelRemoval();
    }

    protected override void ShowErrors()
    {
        SectionError = Draft.ErrorFor(Key);
        foreach (var row in Rows)
        {
            row.ShowErrors(Draft);
            row.ShowRename(Draft);
        }
    }
}

/// <summary>One environment in <see cref="EnvironmentsForm"/>.</summary>
public sealed partial class EnvironmentRow : ObservableObject
{
    /// <summary>
    /// The colours to choose from: none, and the four that have a badge of their own (<see cref="EnvironmentTone.Colours"/>).
    /// Any other colour a profile has is a dot beside a neutral badge.
    /// </summary>
    public static IReadOnlyList<ColourSwatch> StandardColours { get; } =
    [
        new(null, "None: a neutral badge"),
        .. EnvironmentTone.Colours.Select(c => new ColourSwatch(c.Hex, c.Tone.ToString())),
    ];

    private static readonly string[] _olderForm = ["pipelineId", "stageIdentifier", "runTag"];

    private readonly EnvironmentsForm _form;
    private bool _loading;

    internal EnvironmentRow(EnvironmentsForm form, int index)
    {
        _form = form;
        Index = index;
        Colours = [.. StandardColours];
        SelectedColour = Colours[0];
        Field = new PickField(form.Lookups?.WorkItemFields, v => Write(e => ProfileNodes.SetText(e, "workItemField", v.Trim(), removeWhenEmpty: true)), "the project's work item fields");
    }

    /// <summary>The work item field, with the project's fields as a pick list.</summary>
    public PickField Field { get; }

    /// <summary>
    /// What a rename carried with it, under the row ("Renamed in 6 targets and 1 deploy mode."), or what waits for the name
    /// to be unique ("2 targets still name Test: another environment is named Prod."), or null.
    /// </summary>
    [ObservableProperty]
    public partial string? RenameNote { get; private set; }

    /// <summary>Its place, from 0.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Number), nameof(CanMoveUp))]
    public partial int Index { get; private set; }

    /// <summary>Its place, from 1, as the row shows it.</summary>
    public int Number => Index + 1;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The work item field's reference name (the <see cref="Field"/>'s text).</summary>
    public string WorkItemField
    {
        get => Field.Text;
        set => Field.Text = value;
    }

    [ObservableProperty]
    public partial bool Production { get; set; }

    /// <summary>The colours to choose from: the standard ones, and the profile's own when it is another.</summary>
    public ObservableCollection<ColourSwatch> Colours { get; }

    [ObservableProperty]
    public partial ColourSwatch? SelectedColour { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    public partial int Count { get; private set; }

    public bool CanMoveUp => Index > 0;

    public bool CanMoveDown => Index < Count - 1;

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial string? ColourError { get; private set; }

    [ObservableProperty]
    public partial string? FieldError { get; private set; }

    /// <summary>A problem of the entry that is not one field's (older-form pipeline and stage), or null.</summary>
    [ObservableProperty]
    public partial string? RowError { get; private set; }

    /// <summary>Older-form properties the form keeps but does not show (<c>pipelineId</c>, <c>stageIdentifier</c>, <c>runTag</c>).</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    [RelayCommand]
    public void MoveUp() => _form.Move(Index, Index - 1);

    [RelayCommand]
    public void MoveDown() => _form.Move(Index, Index + 1);

    [RelayCommand]
    public void Remove() => _form.AskRemove(Index);

    internal void Load(JsonObject? entry, int index, int count)
    {
        _loading = true;
        try
        {
            Index = index;
            Count = count;
            Name = ProfileNodes.Text(entry, "name");
            Field.Load(ProfileNodes.Text(entry, "workItemField"));
            Production = ProfileNodes.Flag(entry, "production");
            var hex = ProfileNodes.Has(entry, "colour") ? ProfileNodes.Text(entry, "colour") : null;
            var option = Colours.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase));
            if (option is null)
            {
                // The profile's own colour (or a value that is not one yet): kept as a choice of its own.
                foreach (var custom in Colours.Where(c => !StandardColours.Contains(c)).ToList())
                {
                    Colours.Remove(custom);
                }

                option = new ColourSwatch(hex, $"This profile's colour, {hex}");
                Colours.Add(option);
            }

            SelectedColour = option;
            var kept = _olderForm.Where(k => ProfileNodes.Has(entry, k)).ToList();
            KeptNote = kept.Count == 0 ? null : $"Also has {string.Join(", ", kept)} (the older form): kept as it is; Edit as JSON changes them.";
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        var path = $"environments[{Index}]";
        NameError = draft.ErrorFor($"{path}.name");
        ColourError = draft.ErrorFor($"{path}.colour");
        FieldError = draft.ErrorFor($"{path}.workItemField");
        var others = draft.Problems
            .Where(p => p.Path.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase)
                && p.Path is var at
                && !string.Equals(at, $"{path}.name", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(at, $"{path}.colour", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(at, $"{path}.workItemField", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Message)
            .FirstOrDefault();
        RowError = others ?? draft.ErrorFor(path);
    }

    partial void OnNameChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        _form.Rename(Index, value);
    }

    internal void ShowRename(ProfileDraft draft)
    {
        if (draft.Renames.At(Index) is not { } rename || EnvironmentRenames.Same(rename.Original, rename.Name) && rename.IsSettled)
        {
            RenameNote = null;
            return;
        }

        var references = draft.Renames.ReferencesOf(draft.Root, Index);
        var what = references.Count > 0 ? EnvironmentReferences.Describe(references) : null;
        RenameNote = what is null ? null
            : rename.IsSettled ? $"Renamed in {what} too."
            : string.IsNullOrWhiteSpace(rename.Name) ? $"{WordText.Capital(what)} still name {rename.Carried}: they take the new name once it is typed."
            : $"{WordText.Capital(what)} still name {rename.Carried}: {rename.Name.Trim()} is another environment's name or used elsewhere. They take the name once it is unique.";
    }

    partial void OnProductionChanged(bool value) => Write(e =>
    {
        // Ticked: true. Unticked: false where the file says so, else left out (not production).
        if (value)
        {
            ProfileNodes.Set(e, "production", JsonValue.Create(true));
        }
        else if (ProfileNodes.Has(e, "production"))
        {
            ProfileNodes.Set(e, "production", JsonValue.Create(false));
        }
    });

    partial void OnSelectedColourChanged(ColourSwatch? value) => Write(e =>
    {
        if (value?.Hex is { } hex)
        {
            ProfileNodes.Set(e, "colour", JsonValue.Create(hex));
        }
        else
        {
            ProfileNodes.Remove(e, "colour");
        }
    });

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.ChangeRow(Index, change);
        }
    }
}

/// <summary>Versioning: on or off (the Releases page), the repository, the tag and release branch patterns, the main branch, per sprint.</summary>
public sealed partial class VersioningForm : ProfileSectionForm
{
    private JsonNode? _removed;

    public VersioningForm(ProfileDraft draft, ProfileLookups? lookups = null)
        : base(draft)
    {
        Lookups = lookups;
        RepositoryField = new PickField(lookups?.Repositories, v => Section(s => ProfileNodes.SetText(s, "repository", v.Trim(), removeWhenEmpty: false)), "the project's repositories");
        Reload();
    }

    /// <summary>The pick lists (the repositories), or null without a connection.</summary>
    public ProfileLookups? Lookups { get; }

    /// <summary>The repository, with the project's repositories as a pick list.</summary>
    public PickField RepositoryField { get; }

    public override void Opened() => Lookups?.Repositories.LoadForForm();

    public override string Title => "Versioning";

    public override string Key => "versioning";

    public override string Enables => "The Releases page: each sprint's version, its tags and where each is deployed. With deploy targets, the work item pane's Environments.";

    /// <summary>Whether the profile has the section (the Releases page exists only then).</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>The repository's name (the <see cref="RepositoryField"/>'s text).</summary>
    public string Repository
    {
        get => RepositoryField.Text;
        set => RepositoryField.Text = value;
    }

    [ObservableProperty]
    public partial string Tag { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MainBranch { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReleaseBranch { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool PerSprint { get; set; }

    [ObservableProperty]
    public partial string? RepositoryError { get; private set; }

    [ObservableProperty]
    public partial string? TagError { get; private set; }

    [ObservableProperty]
    public partial string? ReleaseBranchError { get; private set; }

    /// <summary>A problem of another part of the section (the freeze window), or null.</summary>
    [ObservableProperty]
    public partial string? OtherError { get; private set; }

    protected override void Load(JsonObject? root)
    {
        var section = root is null ? null : ProfileNodes.Object(root, Key);
        IsOn = section is not null;
        RepositoryField.Load(ProfileNodes.Text(section, "repository"));
        Tag = ProfileNodes.Text(section, "tag");
        MainBranch = ProfileNodes.Text(section, "mainBranch");
        ReleaseBranch = ProfileNodes.Text(section, "releaseBranch");
        PerSprint = ProfileNodes.Flag(section, "perSprint");
    }

    protected override void ShowErrors()
    {
        RepositoryError = Draft.ErrorFor("versioning.repository");
        TagError = Draft.ErrorFor("versioning.tag");
        ReleaseBranchError = Draft.ErrorFor("versioning.releaseBranch");
        OtherError = Draft.ErrorFor("versioning.freezeWindowDays") ?? Draft.ErrorFor(Key);
    }

    partial void OnIsOnChanged(bool value)
    {
        if (IsLoading)
        {
            return;
        }

        Change(root => Switch(root, value));

        // The section's fields now show what it holds (what it had before it was turned off, or the start values).
        Reload();
    }

    private void Switch(JsonObject root, bool value)
    {
        if (value)
        {
            // Turned back on: what was there before it was turned off, else a start with the usual tag pattern.
            var section = _removed ?? new JsonObject { ["repository"] = string.Empty, ["tag"] = "v{major}.{minor}.{patch}" };
            _removed = null;
            ProfileNodes.Set(root, Key, section);
        }
        else if (ProfileNodes.Get(root, Key) is { } existing)
        {
            ProfileNodes.Remove(root, Key);
            _removed = existing;
        }
    }

    partial void OnTagChanged(string value) => Section(s => ProfileNodes.SetText(s, "tag", value.Trim(), removeWhenEmpty: false));

    partial void OnMainBranchChanged(string value) => Section(s => ProfileNodes.SetText(s, "mainBranch", value.Trim(), removeWhenEmpty: true));

    partial void OnReleaseBranchChanged(string value) => Section(s => ProfileNodes.SetText(s, "releaseBranch", value.Trim(), removeWhenEmpty: true));

    partial void OnPerSprintChanged(bool value) => Section(s =>
    {
        if (value || ProfileNodes.Has(s, "perSprint"))
        {
            ProfileNodes.Set(s, "perSprint", JsonValue.Create(value));
        }
    });

    private void Section(Action<JsonObject> change) => Change(root =>
    {
        if (ProfileNodes.Object(root, Key) is { } section)
        {
            change(section);
        }
    });
}

/// <summary>A choice of default merge strategy: none (squash then) or one of the four.</summary>
/// <param name="Value">The strategy, or null for "not set".</param>
/// <param name="Text">It in words, as Azure DevOps's complete dialog names it.</param>
public sealed record MergeStrategyOption(PullRequestMergeStrategy? Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>Pull request defaults: the merge strategy Set auto-complete falls back to.</summary>
public sealed partial class PullRequestsForm : ProfileSectionForm
{
    public PullRequestsForm(ProfileDraft draft)
        : base(draft)
    {
        Reload();
    }

    public override string Title => "Pull request defaults";

    public override string Key => "pullRequests";

    public override string Enables => "The merge strategy Set auto-complete sends when a pull request has none and its target branch has no merge strategy policy.";

    public static IReadOnlyList<MergeStrategyOption> Options { get; } =
    [
        new(null, $"Not set ({ConnectionProfileText.Describe(PullRequestMergeStrategy.Squash)})"),
        new(PullRequestMergeStrategy.Squash, ConnectionProfileText.Describe(PullRequestMergeStrategy.Squash)),
        new(PullRequestMergeStrategy.NoFastForward, ConnectionProfileText.Describe(PullRequestMergeStrategy.NoFastForward)),
        new(PullRequestMergeStrategy.Rebase, ConnectionProfileText.Describe(PullRequestMergeStrategy.Rebase)),
        new(PullRequestMergeStrategy.RebaseMerge, ConnectionProfileText.Describe(PullRequestMergeStrategy.RebaseMerge)),
    ];

    [ObservableProperty]
    public partial MergeStrategyOption? Strategy { get; set; }

    [ObservableProperty]
    public partial string? StrategyError { get; private set; }

    protected override void Load(JsonObject? root)
    {
        var section = root is null ? null : ProfileNodes.Object(root, Key);
        var text = ProfileNodes.Text(section, "defaultMergeStrategy");
        Strategy = Options.FirstOrDefault(o => string.Equals(ProfileDocument.Strategy(o.Value), text, StringComparison.OrdinalIgnoreCase))
            ?? Options[0];
    }

    protected override void ShowErrors() => StrategyError = Draft.ErrorFor("pullRequests.defaultMergeStrategy");

    partial void OnStrategyChanged(MergeStrategyOption? value) => Change(root =>
    {
        var name = ProfileDocument.Strategy(value?.Value);
        if (name is not null)
        {
            ProfileNodes.Set(ProfileNodes.EnsureObject(root, Key), "defaultMergeStrategy", JsonValue.Create(name));
            return;
        }

        if (ProfileNodes.Object(root, Key) is { } section)
        {
            ProfileNodes.Remove(section, "defaultMergeStrategy");
            if (section.Count == 0)
            {
                ProfileNodes.Remove(root, Key);
            }
        }
    });
}
