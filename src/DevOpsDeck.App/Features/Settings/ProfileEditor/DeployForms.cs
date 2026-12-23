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

/// <summary>
/// <c>deployments.deploy</c>: what Deploy queues. On or off (the Deploy action), the pipeline (pick list: name shown, id
/// stored), the modes (each a name, what it deploys: a version or a branch chosen in the dialog, either, or always the same
/// ref (<see cref="DeployFrom"/>); its parameters; the environments it deploys to, in the profile's order) and the parts (each a boolean parameter,
/// its label and whether it starts ticked). The version is the mode's ref: there is no separate version parameter in the
/// format. Any other property is kept. No Avalonia types.
/// </summary>
public sealed partial class DeployEditor : ObservableObject
{
    private const string Path = "deployments.deploy";

    private readonly DeploymentsForm _form;
    private JsonNode? _removed;
    private bool _loading;

    // The open mode, by place: a rename keeps it, a move or an added mode sets it, a removal keeps the place.
    private int _selected;

    internal DeployEditor(DeploymentsForm form)
    {
        _form = form;
        Form = form;
        Pipeline = new PickField(form.Lookups?.Pipelines, v => Write(d => SetNumber(d, "pipeline", v)), "the project's pipelines", idOf: "pipeline");
        Parts = new PartList(form, Path);
    }

    /// <summary>Whether the profile has <c>deploy</c> (the Deploy action).</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    public PickField Pipeline { get; }

    internal DeploymentsForm Form { get; }

    public ObservableCollection<DeployModeEditor> Modes { get; } = [];

    /// <summary>The one mode open beside the list (the others show only their name and a summary), or null without modes.</summary>
    [ObservableProperty]
    public partial DeployModeEditor? SelectedMode { get; private set; }

    public bool HasModes => Modes.Count > 0;

    public PartList Parts { get; }

    [ObservableProperty]
    public partial string? PipelineError { get; private set; }

    /// <summary>Properties the form does not know, kept as they are, or null.</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    public IReadOnlyList<string> EnvironmentNames { get; private set; } = [];

    /// <summary>The main branch the profile names (<c>versioning.mainBranch</c>), else <c>main</c>.</summary>
    internal string MainBranch { get; private set; } = "main";

    /// <summary>What is suggested as an allowed branch: the profile's main and release branches and the usual names; no request.</summary>
    internal IReadOnlyList<PickOption> BranchSuggestions { get; private set; } = [];

    [RelayCommand]
    public void AddMode()
    {
        var names = Modes.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = "New mode";
        for (var n = 2; names.Contains(name); n++)
        {
            name = $"New mode {n.ToString(CultureInfo.InvariantCulture)}";
        }

        _selected = Modes.Count;
        _form.Structural(root =>
        {
            if (ProfileNodes.ObjectAt(root, Path) is { } deploy)
            {
                ProfileNodes.EnsureArray(deploy, "modes").Add((JsonNode)new JsonObject { ["name"] = name, ["ref"] = DeployMode.TagRef });
            }
        });
    }

    /// <summary>Opens the mode at <paramref name="index"/> (the others close).</summary>
    internal void Select(int index)
    {
        _selected = index;
        SelectedMode = Modes.Count == 0 ? null : Modes[Math.Clamp(index, 0, Modes.Count - 1)];
        foreach (var mode in Modes)
        {
            mode.IsSelected = ReferenceEquals(mode, SelectedMode);
        }
    }

    /// <summary>Opens the mode named <paramref name="name"/> (ignoring case); false when there is none.</summary>
    public bool SelectMode(string name)
    {
        var index = Modes.ToList().FindIndex(m => string.Equals(m.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        _form.Page = DeploymentsPage.Deploy;
        Select(index);
        return true;
    }

    internal void Load(JsonObject? section, IReadOnlyList<string> environments, JsonObject? root)
    {
        _loading = true;
        try
        {
            EnvironmentNames = environments;
            var versioning = root is null ? null : ProfileNodes.Object(root, "versioning");
            MainBranch = ProfileNodes.Text(versioning, "mainBranch") is { Length: > 0 } main ? main : "main";
            var release = ProfileNodes.Text(versioning, "releaseBranch");
            var releases = release.IndexOf('{', StringComparison.Ordinal) is > 0 and var brace ? $"{release[..brace]}{BranchPatterns.Any}" : "release/*";
            BranchSuggestions =
            [
                new PickOption(MainBranch, MainBranch, "the main branch"),
                new PickOption(releases, releases, "every release branch"),
                new PickOption("feature/*", "feature/*", "every branch that starts so"),
                new PickOption("hotfix/*", "hotfix/*", "every branch that starts so"),
                new PickOption("*", "*", "every branch"),
            ];
            var deploy = section is null ? null : ProfileNodes.Object(section, "deploy");
            IsOn = deploy is not null;
            Pipeline.Load(ProfileNodes.Text(deploy, "pipeline"));
            Modes.Clear();
            var modes = deploy is null ? null : ProfileNodes.Array(deploy, "modes");
            for (var i = 0; i < (modes?.Count ?? 0); i++)
            {
                var mode = new DeployModeEditor(this, i, modes!.Count);
                mode.Load(modes[i] as JsonObject, environments);
                Modes.Add(mode);
            }

            Parts.Load(deploy);
            OnPropertyChanged(nameof(HasModes));
            Select(_selected);
            var kept = deploy?.Select(p => p.Key).Where(k => !new[] { "pipeline", "modes", "parts" }.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
            KeptNote = kept.Count == 0 ? null : $"Also has {string.Join(", ", kept)}: kept as it is.";
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        PipelineError = draft.ErrorFor($"{Path}.pipeline") ?? draft.ErrorFor(Path);
        foreach (var mode in Modes)
        {
            mode.ShowErrors(draft);
            mode.ProductionWarning = Production(mode, draft.Root);
            mode.EveryBranchWarning = mode.OffersBranches && mode.AllowedBranches.FirstOrDefault(b => BranchPatterns.IsEveryBranch(b.Text)) is { } every
                ? $"{every.Text} allows every branch, unfinished work and other people's included. Allow only those you deploy from, such as main or release/*."
                : null;
            mode.HasProblem = draft.FirstUnder(mode.Path) is not null || mode.EnvironmentsError is not null;
        }

        foreach (var mode in Modes)
        {
            mode.SameParametersWarning = SameParameters(mode);
        }

        Parts.ShowErrors(draft);
    }

    // A mode that offers branches and can reach production: allowed, and said. Nothing listed means every environment.
    private static string? Production(DeployModeEditor mode, JsonObject? root)
    {
        const string Asked = "The dialog asks you to type the environment's name before a branch goes there.";
        if (!mode.OffersBranches || root is null)
        {
            return null;
        }

        if (mode.EveryEnvironment)
        {
            return $"This mode lists no environments, which means every one, production included. {Asked}";
        }

        var named = ProfileNodes.Text(ProfileNodes.Object(root, "release"), "productionEnvironment");
        var production = (ProfileNodes.Array(root, "environments") ?? []).OfType<JsonObject>()
            .Where(e => ProfileNodes.Flag(e, "production") || string.Equals(ProfileNodes.Text(e, "name"), named, StringComparison.OrdinalIgnoreCase))
            .Select(e => ProfileNodes.Text(e, "name"))
            .Where(n => mode.Environments.Any(e => e.IsIncluded && string.Equals(e.Name, n, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return production.Count == 0 ? null : $"A branch can reach {WordText.Join(production)}, which is production. {Asked}";
    }

    // Two modes of the deploy pipeline that send the same run but list different environments: most likely a mode's
    // parameters were copied, and the pipeline deploys further than the mode says. Said on the mode that lists fewer (both
    // when neither holds the other's). A warning only: a pipeline may tell the two apart in a way the profile cannot see.
    private string? SameParameters(DeployModeEditor mode)
    {
        var mine = mode.DeploysTo(EnvironmentNames);
        if (mine.Count == 0)
        {
            return null;
        }

        var sent = mode.Sent(Parts);
        foreach (var other in Modes)
        {
            if (ReferenceEquals(other, mode) || other.Sent(Parts) != sent)
            {
                continue;
            }

            // Without parameters, only the ref is left to tell two runs apart.
            var none = mode.Parameters.IsEmpty && other.Parameters.IsEmpty;
            if (none && !mode.MayShareRefWith(other))
            {
                continue;
            }

            var theirs = other.DeploysTo(EnvironmentNames);
            if (theirs.All(e => mine.Contains(e, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }

            var where = other.EveryEnvironment ? "every environment" : WordText.Join(theirs);
            var what = none ? "Sends no parameters, like" : "Sends the same parameters as";
            return $"{what} {other.Shown}, which deploys to {where}. The pipeline may deploy there too.";
        }

        return null;
    }

    internal void WriteMode(int index, Action<JsonObject> change) => Write(d =>
    {
        if (ProfileNodes.Array(d, "modes") is { } modes && index < modes.Count && modes[index] is JsonObject mode)
        {
            change(mode);
        }
    });

    internal void MoveMode(int from, int to)
    {
        if (to < 0 || to >= Modes.Count)
        {
            return;
        }

        _selected = to;
        _form.Structural(root =>
        {
            if (ProfileNodes.At(root, $"{Path}.modes") is JsonArray modes)
            {
                ProfileNodes.Move(modes, from, to);
            }
        });
    }

    internal void RemoveMode(int index) => _form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, Path) is { } deploy && ProfileNodes.Array(deploy, "modes") is { } modes && index < modes.Count)
        {
            modes.RemoveAt(index);
            if (modes.Count == 0)
            {
                ProfileNodes.Remove(deploy, "modes");
            }
        }
    });

    partial void OnIsOnChanged(bool value)
    {
        if (_loading || _form.IsFilling)
        {
            return;
        }

        _form.Structural(root =>
        {
            var section = ProfileNodes.EnsureObject(root, "deployments");
            if (value)
            {
                var deploy = _removed ?? new JsonObject
                {
                    ["pipeline"] = 0,
                    ["modes"] = new JsonArray(new JsonObject { ["name"] = "Release", ["ref"] = DeployMode.TagRef }),
                };
                _removed = null;
                ProfileNodes.Set(section, "deploy", deploy);
            }
            else if (ProfileNodes.Get(section, "deploy") is { } existing)
            {
                ProfileNodes.Remove(section, "deploy");
                _removed = existing;
            }
        });
    }

    internal static void SetNumber(JsonObject node, string name, string text)
    {
        if (ProfileNodes.Number(text) is { } number)
        {
            ProfileNodes.Set(node, name, number);
        }
        else
        {
            // A pipeline is required: an empty one is 0, which the draft reports ("needs a pipeline above 0").
            ProfileNodes.Set(node, name, JsonValue.Create(0));
        }
    }

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.WriteAt(Path, change);
        }
    }
}

/// <summary>
/// The parts of a deploy or a redeploy (<c>…parts</c>): each a boolean parameter a run can leave out, its label in the
/// dialog and whether it starts ticked. Added, removed and reordered; each entry changed in place, so a property the form
/// does not know stays.
/// </summary>
public sealed partial class PartList : ObservableObject
{
    private readonly DeploymentsForm _form;
    private readonly string _holder;
    private readonly bool _keepEmpty;

    /// <param name="form">The Deployments form.</param>
    /// <param name="holder">The object holding <c>parts</c> (<c>deployments.deploy</c>, a mode).</param>
    /// <param name="keepEmpty">Whether removing the last part keeps <c>"parts": []</c> (a mode's own list) instead of leaving it out.</param>
    internal PartList(DeploymentsForm form, string holder, bool keepEmpty = false)
    {
        _form = form;
        _holder = holder;
        _keepEmpty = keepEmpty;
    }

    public ObservableCollection<DeployPartEditor> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    [RelayCommand]
    public void Add() => _form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, _holder) is { } holder)
        {
            ProfileNodes.EnsureArray(holder, "parts").Add((JsonNode)new JsonObject { ["parameter"] = string.Empty });
        }
    });

    internal string PathOf(int index) => $"{_holder}.parts[{index.ToString(CultureInfo.InvariantCulture)}]";

    internal void Load(JsonObject? holder)
    {
        Rows.Clear();
        var parts = holder is null ? null : ProfileNodes.Array(holder, "parts");
        for (var i = 0; i < (parts?.Count ?? 0); i++)
        {
            var row = new DeployPartEditor(this, i, parts!.Count);
            row.Load(parts[i] as JsonObject);
            Rows.Add(row);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        foreach (var row in Rows)
        {
            row.Error = draft.ErrorFor($"{PathOf(row.Index)}.parameter") ?? draft.FirstUnder(PathOf(row.Index))?.Message;
        }
    }

    internal void Write(int index, Action<JsonObject> change) => _form.WriteAt(PathOf(index), change);

    internal void Move(int from, int to)
    {
        if (to < 0 || to >= Rows.Count)
        {
            return;
        }

        _form.Structural(root =>
        {
            if (ProfileNodes.At(root, $"{_holder}.parts") is JsonArray parts)
            {
                ProfileNodes.Move(parts, from, to);
            }
        });
    }

    internal void Remove(int index) => _form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, _holder) is { } holder && ProfileNodes.Array(holder, "parts") is { } parts && index < parts.Count)
        {
            parts.RemoveAt(index);
            if (parts.Count == 0 && !_keepEmpty)
            {
                ProfileNodes.Remove(holder, "parts");
            }
        }
    });
}

/// <summary>One part (<c>{ "parameter": "deployApi", "label": "API", "default": false }</c>).</summary>
public sealed partial class DeployPartEditor : ObservableObject
{
    private readonly PartList _list;
    private bool _loading;

    internal DeployPartEditor(PartList list, int index, int count)
    {
        _list = list;
        Index = index;
        Count = count;
    }

    public int Index { get; }

    public int Count { get; }

    public bool CanMoveUp => Index > 0;

    public bool CanMoveDown => Index < Count - 1;

    [ObservableProperty]
    public partial string Parameter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    /// <summary>Whether it starts ticked in the dialog (true when left out).</summary>
    [ObservableProperty]
    public partial bool StartsTicked { get; set; } = true;

    [ObservableProperty]
    public partial string? Error { get; internal set; }

    /// <summary>The row's name for its buttons' tooltips.</summary>
    public string ItemName => string.IsNullOrWhiteSpace(Label) ? Parameter : Label;

    [RelayCommand]
    public void MoveUp() => _list.Move(Index, Index - 1);

    [RelayCommand]
    public void MoveDown() => _list.Move(Index, Index + 1);

    [RelayCommand]
    public void Remove() => _list.Remove(Index);

    internal void Load(JsonObject? part)
    {
        _loading = true;
        try
        {
            Parameter = ProfileNodes.Text(part, "parameter");
            Label = ProfileNodes.Text(part, "label");
            StartsTicked = !(part is not null && ProfileNodes.Get(part, "default") is JsonValue value
                && value.GetValueKind() == System.Text.Json.JsonValueKind.False);
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnParameterChanged(string value) => Write(p => ProfileNodes.SetText(p, "parameter", value.Trim(), removeWhenEmpty: false));

    partial void OnLabelChanged(string value) => Write(p => ProfileNodes.SetText(p, "label", value, removeWhenEmpty: true));

    partial void OnStartsTickedChanged(bool value) => Write(p =>
    {
        // Unticked: false. Ticked: true where the file says so, else left out (ticked).
        if (!value)
        {
            ProfileNodes.Set(p, "default", JsonValue.Create(false));
        }
        else if (ProfileNodes.Has(p, "default"))
        {
            ProfileNodes.Set(p, "default", JsonValue.Create(true));
        }
    });

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _list.Write(Index, change);
        }
    }
}

/// <summary>
/// <c>deployments.redeploy</c>: what Redeploy queues. On or off (the Redeploy action), the pipeline (pick list), the
/// parameter that names the environment, the one that names the source run, and the parts. Any other property is kept.
/// </summary>
public sealed partial class RedeployEditor : ObservableObject
{
    private readonly DeploymentsForm _form;
    private readonly string _parent;
    private JsonNode? _removed;
    private bool _loading;

    /// <param name="form">The Deployments form.</param>
    /// <param name="parent">The object that holds <c>redeploy</c>: the section (<c>deployments</c>) or an app's own-pipeline Deploy.</param>
    internal RedeployEditor(DeploymentsForm form, string parent = "deployments")
    {
        _form = form;
        _parent = parent;
        Path = $"{parent}.redeploy";
        Pipeline = new PickField(form.Lookups?.Pipelines, v => Write(r => DeployEditor.SetNumber(r, "pipeline", v)), "the project's pipelines", idOf: "pipeline");
        Parts = new PartList(form, Path);
    }

    /// <summary>Its path in the file (<c>deployments.redeploy</c>, <c>deployments.appDeploys[0].redeploy</c>).</summary>
    public string Path { get; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    public PickField Pipeline { get; }

    [ObservableProperty]
    public partial string EnvironmentParameter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SourceRunParameter { get; set; } = string.Empty;

    public PartList Parts { get; }

    [ObservableProperty]
    public partial string? PipelineError { get; private set; }

    [ObservableProperty]
    public partial string? EnvironmentParameterError { get; private set; }

    [ObservableProperty]
    public partial string? SourceRunParameterError { get; private set; }

    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>Fills it from the object holding <c>redeploy</c> (the section, an app's own-pipeline Deploy).</summary>
    internal void Load(JsonObject? section)
    {
        _loading = true;
        try
        {
            var redeploy = section is null ? null : ProfileNodes.Object(section, "redeploy");
            IsOn = redeploy is not null;
            Pipeline.Load(ProfileNodes.Text(redeploy, "pipeline"));
            EnvironmentParameter = ProfileNodes.Text(redeploy, "environmentParameter");
            SourceRunParameter = ProfileNodes.Text(redeploy, "sourceRunParameter");
            Parts.Load(redeploy);
            var kept = redeploy?.Select(p => p.Key)
                .Where(k => !new[] { "pipeline", "environmentParameter", "sourceRunParameter", "parts" }.Contains(k, StringComparer.OrdinalIgnoreCase))
                .ToList() ?? [];
            KeptNote = kept.Count == 0 ? null : $"Also has {string.Join(", ", kept)}: kept as it is.";
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        PipelineError = draft.ErrorFor($"{Path}.pipeline") ?? draft.ErrorFor(Path);
        EnvironmentParameterError = draft.ErrorFor($"{Path}.environmentParameter");
        SourceRunParameterError = draft.ErrorFor($"{Path}.sourceRunParameter");
        Parts.ShowErrors(draft);
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading || _form.IsFilling)
        {
            return;
        }

        _form.Structural(root =>
        {
            var section = _parent == "deployments" ? ProfileNodes.EnsureObject(root, "deployments") : ProfileNodes.ObjectAt(root, _parent);
            if (section is null)
            {
                return;
            }

            if (value)
            {
                var redeploy = _removed ?? new JsonObject
                {
                    ["pipeline"] = 0,
                    ["environmentParameter"] = "environment",
                    ["sourceRunParameter"] = "redeployOf",
                };
                _removed = null;
                ProfileNodes.Set(section, "redeploy", redeploy);
            }
            else if (ProfileNodes.Get(section, "redeploy") is { } existing)
            {
                ProfileNodes.Remove(section, "redeploy");
                _removed = existing;
            }
        });
    }

    partial void OnEnvironmentParameterChanged(string value) => Write(r => ProfileNodes.SetText(r, "environmentParameter", value.Trim(), removeWhenEmpty: false));

    partial void OnSourceRunParameterChanged(string value) => Write(r => ProfileNodes.SetText(r, "sourceRunParameter", value.Trim(), removeWhenEmpty: false));

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.WriteAt(Path, change);
        }
    }
}
