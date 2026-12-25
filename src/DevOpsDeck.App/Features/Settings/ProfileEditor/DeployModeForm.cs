using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What holds a list of environments ticked (a deploy mode, an app's own-pipeline Deploy) and writes it.</summary>
internal interface IEnvironmentChoice
{
    void WriteEnvironments();
}

/// <summary>An environment a deploy mode (or an app's own pipeline) may deploy to, ticked when it does.</summary>
public sealed partial class ModeEnvironment : ObservableObject
{
    private readonly IEnvironmentChoice _mode;
    private readonly bool _ready;

    internal ModeEnvironment(IEnvironmentChoice mode, string name, bool isIncluded, bool isKnown)
    {
        _mode = mode;
        Name = name;
        IsKnown = isKnown;
        IsIncluded = isIncluded;
        _ready = true;
    }

    public string Name { get; }

    /// <summary>Whether <c>environments</c> lists it (else it is one the mode names that the profile does not have).</summary>
    public bool IsKnown { get; }

    public string Text => IsKnown ? Name : $"{Name} (not in environments)";

    [ObservableProperty]
    public partial bool IsIncluded { get; set; }

    partial void OnIsIncludedChanged(bool value)
    {
        if (_ready)
        {
            _mode.WriteEnvironments();
        }
    }
}

/// <summary>What a deploy mode deploys: its <c>ref</c>, as the form's four choices.</summary>
public enum DeployFrom
{
    /// <summary>A version chosen in the dialog (<c>"ref": "tag"</c>).</summary>
    Version,

    /// <summary>A branch chosen in the dialog, of those allowed (<c>"ref": "branch"</c>).</summary>
    Branch,

    /// <summary>Either, chosen in the dialog (<c>"ref": "any"</c>).</summary>
    Either,

    /// <summary>Always the same ref (<c>"ref": "refs/heads/main"</c>).</summary>
    Always,
}

/// <summary>A choice of what a mode deploys, with what it means.</summary>
public sealed record DeployFromOption(DeployFrom Value, string Text, string Note)
{
    public override string ToString() => Text;
}

/// <summary>A branch, or a pattern of them, a deploy mode allows: a chip whose click removes it.</summary>
/// <param name="Text">As written: <c>main</c>, <c>feature/*</c>.</param>
/// <param name="Remove">Removes it.</param>
public sealed record AllowedBranch(string Text, IRelayCommand Remove);

/// <summary>One deploy mode (<c>deployments.deploy.modes[i]</c>).</summary>
public sealed partial class DeployModeEditor : ObservableObject, IEnvironmentChoice
{
    private readonly DeployEditor _deploy;
    private bool _loading;

    internal DeployModeEditor(DeployEditor deploy, int index, int count)
    {
        _deploy = deploy;
        Index = index;
        Count = count;
        Parameters = new ParameterList(change => deploy.WriteMode(index, change), "parameters");
        Parts = new PartList(deploy.Form, Path, keepEmpty: true);
    }

    public int Index { get; }

    public int Count { get; }

    public string Path => $"deployments.deploy.modes[{Index.ToString(CultureInfo.InvariantCulture)}]";

    public bool CanMoveUp => Index > 0;

    public bool CanMoveDown => Index < Count - 1;

    /// <summary>Whether it is the mode open beside the list.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>Whether it has a problem (its row in the list shows one).</summary>
    [ObservableProperty]
    public partial bool HasProblem { get; internal set; }

    /// <summary>The name shown in the list ("(no name)" while empty).</summary>
    public string Shown => string.IsNullOrWhiteSpace(Name) ? "(no name)" : Name;

    /// <summary>The list's second line: "version → Test, Prod · own parts", "a branch → Test", "refs/heads/main → every environment".</summary>
    public string Summary
    {
        get
        {
            var from = From switch
            {
                DeployFrom.Version => "version",
                DeployFrom.Branch => "a branch",
                DeployFrom.Either => "version or branch",
                DeployFrom.Always => Ref.Trim().Length > 0 ? Ref.Trim() : "(no ref)",
            };
            var to = EveryEnvironment
                ? "every environment"
                : Environments.Any(e => e.IsIncluded) ? string.Join(", ", Environments.Where(e => e.IsIncluded).Select(e => e.Name)) : "nowhere";
            return HasOwnParts ? $"{from} → {to} · own parts" : $"{from} → {to}";
        }
    }

    [RelayCommand]
    public void Select() => _deploy.Select(Index);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Shown))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>What it deploys (its <c>ref</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Choice))]
    [NotifyPropertyChangedFor(nameof(UsesRef))]
    [NotifyPropertyChangedFor(nameof(OffersBranches))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial DeployFrom From { get; set; }

    public static IReadOnlyList<DeployFromOption> Choices { get; } =
    [
        new(DeployFrom.Version, "A version, chosen in the dialog", "Only tags. For releases."),
        new(DeployFrom.Branch, "A branch, chosen in the dialog", "Only the branches you allow."),
        new(DeployFrom.Either, "A version or a branch, chosen in the dialog", "Tags, and the branches you allow."),
        new(DeployFrom.Always, "Always the same branch", "Nothing to choose in the dialog."),
    ];

    /// <summary><see cref="From"/> as the list shows it (a list that is taken away sets null, which changes nothing).</summary>
    public DeployFromOption? Choice
    {
        get => Choices.First(c => c.Value == From);
        set => From = value?.Value ?? From;
    }

    public bool UsesRef => From == DeployFrom.Always;

    /// <summary>Whether the dialog offers branches: the allowed ones and the one suggested first show.</summary>
    public bool OffersBranches => From is DeployFrom.Branch or DeployFrom.Either;

    /// <summary>The branches the mode allows (<c>branches</c>), as chips.</summary>
    public ObservableCollection<AllowedBranch> AllowedBranches { get; } = [];

    /// <summary>The branch being added: typed, or picked from <see cref="AddMatches"/>.</summary>
    [ObservableProperty]
    public partial string AddText { get; set; } = string.Empty;

    /// <summary>What is typed while the list is open; the control sets it.</summary>
    [ObservableProperty]
    public partial string AddQuery { get; set; } = string.Empty;

    /// <summary>What can be added and is not yet: the profile's own branches and the usual names.</summary>
    public ObservableCollection<PickOption> AddMatches { get; } = [];

    /// <summary>Why what is typed cannot be added, or null.</summary>
    [ObservableProperty]
    public partial string? AddError { get; private set; }

    /// <summary>The branch the dialog starts at (<c>defaultBranch</c>); empty: none.</summary>
    [ObservableProperty]
    public partial string DefaultBranch { get; set; } = string.Empty;

    /// <summary>The allowed branches that are one branch (no <c>*</c>), for <see cref="DefaultBranch"/>.</summary>
    public ObservableCollection<PickOption> DefaultMatches { get; } = [];

    [ObservableProperty]
    public partial string? BranchesError { get; private set; }

    [ObservableProperty]
    public partial string? DefaultBranchError { get; private set; }

    /// <summary>One of the allowed branches is <c>*</c> alone, so every branch can be deployed: said, never blocking; or null.</summary>
    [ObservableProperty]
    public partial string? EveryBranchWarning { get; internal set; }

    /// <summary>A branch can reach production from this mode: said, never blocking; or null.</summary>
    [ObservableProperty]
    public partial string? ProductionWarning { get; internal set; }

    /// <summary>Allows what <see cref="AddText"/> says; a full branch ref is that branch. Nothing typed, or one there already, does nothing.</summary>
    [RelayCommand]
    public void AddBranch()
    {
        var typed = BranchOf(AddText);
        if (typed.Length == 0)
        {
            return;
        }

        if (BranchPatterns.Problem(typed) is { } problem)
        {
            AddError = $"{typed} {problem}.";
            return;
        }

        AddText = string.Empty;
        AddQuery = string.Empty;
        if (AllowedBranches.Any(b => string.Equals(b.Text, typed, StringComparison.Ordinal)))
        {
            return;
        }

        Allow(typed);
        WriteBranches();
    }

    private void Allow(string text)
    {
        AllowedBranch? added = null;
        added = new AllowedBranch(text, new RelayCommand(() =>
        {
            AllowedBranches.Remove(added!);
            SuggestBranches();
            WriteBranches();
        }));
        AllowedBranches.Add(added);
        SuggestBranches();
    }

    private void SuggestBranches()
    {
        AddMatches.Clear();
        foreach (var option in _deploy.BranchSuggestions
            .Where(o => o.Label.Contains(AddQuery.Trim(), StringComparison.OrdinalIgnoreCase) && !AllowedBranches.Any(b => string.Equals(b.Text, o.Value, StringComparison.Ordinal))))
        {
            AddMatches.Add(option);
        }

        DefaultMatches.Clear();
        foreach (var branch in AllowedBranches.Where(b => BranchPatterns.IsBranchName(b.Text)))
        {
            DefaultMatches.Add(new PickOption(branch.Text, branch.Text));
        }
    }

    private void WriteBranches() => Write(PutBranches);

    private void PutBranches(JsonObject mode)
    {
        ProfileNodes.Set(mode, "branches", new JsonArray([.. AllowedBranches.Select(b => (JsonNode?)JsonValue.Create(b.Text))]));
        ProfileNodes.SetText(mode, "defaultBranch", BranchOf(DefaultBranch), removeWhenEmpty: true);
    }

    // A branch's short name: as typed, or that of its full ref.
    private static string BranchOf(string text) => GitRefs.Branch(text.Trim()) ?? string.Empty;

    /// <summary>The full ref a run is queued from when it always is the same one (<c>refs/heads/main</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string Ref { get; set; } = string.Empty;

    /// <summary>The template parameters the mode sends.</summary>
    public ParameterList Parameters { get; }

    /// <summary>Another mode sends the same run to environments this one does not list, or null.</summary>
    [ObservableProperty]
    public partial string? SameParametersWarning { get; internal set; }

    /// <summary>What the run is queued at, as the profile has it: <c>tag</c>, <c>branch</c>, <c>any</c> or a full ref.</summary>
    internal string QueuedRef => RefOf(From);

    private string RefOf(DeployFrom from) => from switch
    {
        DeployFrom.Version => DeployMode.TagRef,
        DeployFrom.Branch => DeployMode.BranchRef,
        DeployFrom.Either => DeployMode.AnyRef,
        DeployFrom.Always => Queued(Ref),
    };

    // Whether a run of this mode and one of the other can be queued at the same ref. Two modes that both offer branches count
    // as such, whatever each allows: patterns can overlap in ways not worth telling apart for a warning.
    internal bool MayShareRefWith(DeployModeEditor other)
    {
        var mine = new DeployMode(Name, QueuedRef, Branches: [.. AllowedBranches.Select(b => b.Text)]);
        var theirs = new DeployMode(other.Name, other.QueuedRef, Branches: [.. other.AllowedBranches.Select(b => b.Text)]);
        return (mine.OffersVersions && theirs.OffersVersions)
            || (mine.OffersBranches && theirs.OffersBranches)
            || DeploymentRules.DeploysFrom(mine, theirs.Ref)
            || DeploymentRules.DeploysFrom(theirs, mine.Ref);
    }

    // The names and values the mode's run sends: its parameters (the first of a repeated name, as written) and the parts
    // it offers, its own or the deploy's.
    internal string Sent(PartList shared)
    {
        var parameters = Parameters.Rows
            .Where(r => r.Name.Trim().Length > 0)
            .DistinctBy(r => r.Name.Trim(), StringComparer.Ordinal)
            .Select(r => $"{r.Name.Trim()}={r.Value}");
        var parts = (HasOwnParts ? Parts : shared).Rows
            .Where(r => r.Parameter.Trim().Length > 0)
            .Select(r => $"part {r.Parameter.Trim()}");
        return string.Join('\n', parameters.Concat(parts).Order(StringComparer.Ordinal));
    }

    internal List<string> DeploysTo(IReadOnlyList<string> environments) => EveryEnvironment
        ? [.. environments]
        : [.. Environments.Where(e => e.IsIncluded).Select(e => e.Name)];

    // A plain branch name typed in the form is that branch's ref ("main" is "refs/heads/main"); a ref, "tag" and nothing
    // stay as typed. Edit as JSON has no such reading.
    private static string Queued(string text)
    {
        var typed = text.Trim();
        return typed.Length == 0 || typed.StartsWith("refs/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(typed, DeployMode.TagRef, StringComparison.OrdinalIgnoreCase)
            ? typed
            : GitRefs.HeadsPrefix + typed;
    }

    /// <summary>The ref field was left: a plain branch name shows as the ref the profile has.</summary>
    public void CommitRef()
    {
        if (UsesRef)
        {
            Ref = Queued(Ref);
        }
    }

    /// <summary>
    /// Whether the mode has its own <c>parts</c> (the docs part only in the normal mode); else it offers the deploy's
    /// parts. Its own list stays its own when emptied (<c>[]</c>: no parts in this mode).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesSharedParts))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial bool HasOwnParts { get; private set; }

    public bool UsesSharedParts => !HasOwnParts;

    /// <summary>The mode's own parts, when it has them.</summary>
    public PartList Parts { get; }

    /// <summary>Gives the mode its own parts, starting as a copy of the deploy's.</summary>
    [RelayCommand]
    public void UseOwnParts() => _deploy.Form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, Path) is { } mode && !ProfileNodes.Has(mode, "parts"))
        {
            var shared = ProfileNodes.At(root, "deployments.deploy.parts") as JsonArray;
            ProfileNodes.Set(mode, "parts", shared?.DeepClone() ?? new JsonArray());
        }
    });

    /// <summary>Goes back to the deploy's parts: the mode's own list goes.</summary>
    [RelayCommand]
    public void UseSharedParts() => _deploy.Form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, Path) is { } mode)
        {
            ProfileNodes.Remove(mode, "parts");
        }
    });

    /// <summary>The profile's environments (and any other it names), ticked when the mode deploys to them.</summary>
    public ObservableCollection<ModeEnvironment> Environments { get; } = [];

    /// <summary>
    /// Whether the mode has no <c>environments</c>: Deploy offers it on every environment, production included. Its own
    /// state, never the result of unticking boxes: ticked, the list goes; unticked, every environment is listed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListsEnvironments))]
    public partial bool EveryEnvironment { get; set; }

    /// <summary>Whether the mode lists its environments (the boxes show).</summary>
    public bool ListsEnvironments => !EveryEnvironment;

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial string? RefError { get; private set; }

    [ObservableProperty]
    public partial string? EnvironmentsError { get; private set; }

    [RelayCommand]
    public void MoveUp() => _deploy.MoveMode(Index, Index - 1);

    [RelayCommand]
    public void MoveDown() => _deploy.MoveMode(Index, Index + 1);

    [RelayCommand]
    public void Remove() => _deploy.RemoveMode(Index);

    internal void Load(JsonObject? mode, IReadOnlyList<string> environments)
    {
        _loading = true;
        try
        {
            Name = ProfileNodes.Text(mode, "name");
            var queued = ProfileNodes.Text(mode, "ref");
            From = queued.ToUpperInvariant() switch
            {
                "" or "TAG" => DeployFrom.Version,
                "BRANCH" => DeployFrom.Branch,
                "ANY" => DeployFrom.Either,
                _ => DeployFrom.Always,
            };
            Ref = UsesRef ? queued : string.Empty;
            AllowedBranches.Clear();
            foreach (var branch in ProfileNodes.Texts(mode, "branches"))
            {
                Allow(branch);
            }

            SuggestBranches();
            DefaultBranch = ProfileNodes.Text(mode, "defaultBranch");
            Parameters.Load(mode);
            HasOwnParts = mode is not null && ProfileNodes.Has(mode, "parts");
            Parts.Load(mode);
            var named = ProfileNodes.Texts(mode, "environments");
            EveryEnvironment = mode is not null && !ProfileNodes.Has(mode, "environments");
            Environments.Clear();
            foreach (var environment in environments)
            {
                Environments.Add(new ModeEnvironment(this, environment, named.Contains(environment, StringComparer.OrdinalIgnoreCase), isKnown: true));
            }

            foreach (var other in named.Where(n => !environments.Contains(n, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Environments.Add(new ModeEnvironment(this, other, isIncluded: true, isKnown: false));
            }
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(Summary));
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        NameError = draft.ErrorFor($"{Path}.name") ?? draft.ErrorFor(Path);
        // The draft's message speaks of the file; the field has its own.
        RefError = draft.ErrorFor($"{Path}.ref") is null ? null : "Write a branch, such as main, or choose a version above.";
        BranchesError = !OffersBranches || draft.FirstUnder($"{Path}.branches") is null ? null
            : AllowedBranches.FirstOrDefault(b => BranchPatterns.Problem(b.Text) is not null) is { } bad ? $"\"{bad.Text}\" {BranchPatterns.Problem(bad.Text)}."
            : "Add at least one branch this mode allows, such as main or feature/*.";
        DefaultBranchError = !OffersBranches || draft.ErrorFor($"{Path}.defaultBranch") is null ? null
            : $"{BranchOf(DefaultBranch)} is not one of the allowed branches: allow it above, or suggest another.";
        EnvironmentsError = draft.ErrorFor($"{Path}.environments")
            ?? (ListsEnvironments && !Environments.Any(e => e.IsIncluded)
                ? "Deploys to no environment: Deploy offers this mode nowhere. Tick one, or Every environment."
                : null);
        Parameters.Error = draft.ErrorFor($"{Path}.parameters");
        Parts.ShowErrors(draft);
    }

    /// <summary>Writes the ticked environments: the profile's in promotion order, then the others it named.</summary>
    public void WriteEnvironments()
    {
        if (_loading)
        {
            return;
        }

        OnPropertyChanged(nameof(Summary));

        // An empty list is written as such (no environment), never left out: left out means every environment.
        _deploy.WriteMode(Index, m => ProfileNodes.Set(m, "environments",
            new JsonArray([.. Environments.Where(e => e.IsIncluded).Select(e => (JsonNode?)JsonValue.Create(e.Name))])));
    }

    partial void OnEveryEnvironmentChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        OnPropertyChanged(nameof(Summary));

        // Every environment: the list goes. Back to a list: every environment the profile has, ticked (the same meaning,
        // now fixed to those), so the change alone deploys nowhere new.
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

        _deploy.WriteMode(Index, m =>
        {
            if (value)
            {
                ProfileNodes.Remove(m, "environments");
            }
            else
            {
                ProfileNodes.Set(m, "environments", new JsonArray([.. Environments.Where(e => e.IsIncluded).Select(e => (JsonNode?)JsonValue.Create(e.Name))]));
            }
        });
    }

    partial void OnNameChanged(string value) => Write(m => ProfileNodes.SetText(m, "name", value, removeWhenEmpty: false));

    partial void OnFromChanged(DeployFrom value)
    {
        if (_loading)
        {
            return;
        }

        // The first time branches are offered: only the branch it always deployed, or the main one, and that one first.
        if (OffersBranches && AllowedBranches.Count == 0)
        {
            var fixedBranch = Queued(Ref);
            var first = fixedBranch.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) && BranchPatterns.IsBranchName(GitRefs.Branch(fixedBranch))
                ? GitRefs.Branch(fixedBranch)! : _deploy.MainBranch;
            Allow(first);
            _loading = true;
            DefaultBranch = first;
            _loading = false;
        }

        // What means nothing for the choice goes from the file; the form keeps it, so choosing back brings it back.
        Write(m =>
        {
            ProfileNodes.Set(m, "ref", JsonValue.Create(RefOf(value)));
            if (OffersBranches)
            {
                PutBranches(m);
            }
            else
            {
                ProfileNodes.Remove(m, "branches");
                ProfileNodes.Remove(m, "defaultBranch");
            }
        });
    }

    partial void OnAddTextChanged(string value) => AddError = null;

    partial void OnAddQueryChanged(string value) => SuggestBranches();

    partial void OnDefaultBranchChanged(string value)
    {
        if (OffersBranches)
        {
            WriteBranches();
        }
    }

    partial void OnRefChanged(string value)
    {
        if (UsesRef)
        {
            Write(m => ProfileNodes.Set(m, "ref", JsonValue.Create(Queued(value))));
        }
    }

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _deploy.WriteMode(Index, change);
        }
    }
}
