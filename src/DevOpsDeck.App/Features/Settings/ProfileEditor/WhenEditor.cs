using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// A target's <c>when</c>: one group of parameter rows per alternative, any of which counts a run ("or"), all of a group's
/// rows required ("and"). The file's two forms: one group is written as the one map every older profile has
/// (<c>{ "deployApi": "true" }</c>), two or more as a list of maps. A profile without <c>when</c> shows one empty group
/// (nothing written until a row has a name), so a target with one group looks as it did before "or" existed. Adding an
/// alternative writes an empty group, which the draft reports until it has a parameter; removing one leaves the map form
/// again at one group. No Avalonia types.
/// </summary>
public sealed partial class WhenEditor : ObservableObject
{
    private const string Key = "when";

    private readonly DeploymentsForm _form;
    private readonly string _path;

    /// <param name="form">The Deployments form, whose draft it writes.</param>
    /// <param name="path">The target's path (<c>deployments.targets[2]</c>).</param>
    internal WhenEditor(DeploymentsForm form, string path)
    {
        _form = form;
        _path = path;
    }

    /// <summary>The groups, in the file's order; one (empty) without <c>when</c>.</summary>
    public ObservableCollection<WhenGroup> Groups { get; } = [];

    /// <summary>Whether there is more than one group (each then says "or" and has Remove).</summary>
    public bool HasAlternatives => Groups.Count > 1;

    /// <summary>Whether it has no condition at all (one group, no rows): every run counts, and only "Add a condition" shows.</summary>
    public bool HasNoConditions => Groups.Count == 1 && Groups[0].Parameters.IsEmpty;

    public bool HasConditions => !HasNoConditions;

    /// <summary>Adds the first condition's row (written once it has a name).</summary>
    [RelayCommand]
    public void AddCondition()
    {
        if (Groups.Count > 0)
        {
            Groups[0].Parameters.Add();
        }
    }

    /// <summary>The draft's problem with <c>when</c> as a whole (an empty list), or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; internal set; }

    /// <summary>Adds an empty group: a second way a run counts.</summary>
    [RelayCommand]
    public void AddAlternative() => _form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, _path) is not { } target)
        {
            return;
        }

        var groups = Read(target);
        while (groups.Count < Math.Max(1, Groups.Count))
        {
            groups.Add(new JsonObject());
        }

        groups.Add(new JsonObject());
        Write(target, groups, keepEmpty: true);
    });

    internal void Load(JsonObject? target)
    {
        Groups.Clear();
        var groups = target is null ? [] : Read(target);
        if (groups.Count == 0)
        {
            groups.Add(new JsonObject());
        }

        for (var i = 0; i < groups.Count; i++)
        {
            var group = new WhenGroup(this, i, groups.Count);
            group.Parameters.Load(new JsonObject { [Key] = groups[i].DeepClone() });
            group.Parameters.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ParameterList.IsEmpty))
                {
                    OnPropertyChanged(nameof(HasNoConditions));
                    OnPropertyChanged(nameof(HasConditions));
                }
            };
            Groups.Add(group);
        }

        OnPropertyChanged(nameof(HasAlternatives));
        OnPropertyChanged(nameof(HasNoConditions));
        OnPropertyChanged(nameof(HasConditions));
    }

    internal void ShowErrors(ProfileDraft draft)
    {
        // The problem with when as a whole shows above the groups, so it is seen also while no condition shows (an empty
        // list, "when": [], reads as no condition and is refused); a group's own problem shows beside its rows.
        Error = Groups.Count > 1 || HasNoConditions ? draft.ErrorFor($"{_path}.{Key}") : null;
        foreach (var group in Groups)
        {
            group.Parameters.Error = Groups.Count == 1
                ? (HasNoConditions ? null : draft.ErrorFor($"{_path}.{Key}")) ?? draft.ErrorFor($"{_path}.{Key}[0]")
                : draft.ErrorFor($"{_path}.{Key}[{group.Index.ToString(CultureInfo.InvariantCulture)}]");
        }
    }

    // A group's rows changed: the ParameterList writes its map into a holder of its own, which goes in its place.
    internal void WriteGroup(int index, Action<JsonObject> change) => _form.WriteAt(_path, target =>
    {
        var groups = Read(target);
        while (groups.Count <= index)
        {
            groups.Add(new JsonObject());
        }

        var holder = new JsonObject { [Key] = groups[index].DeepClone() };
        change(holder);
        groups[index] = ProfileNodes.Object(holder, Key) is { } written ? (JsonObject)written.DeepClone() : new JsonObject();
        Write(target, groups, keepEmpty: Groups.Count > 1);
    });

    internal void Remove(int index) => _form.Structural(root =>
    {
        if (ProfileNodes.ObjectAt(root, _path) is not { } target)
        {
            return;
        }

        var groups = Read(target);
        if (index < groups.Count)
        {
            groups.RemoveAt(index);
        }

        Write(target, groups, keepEmpty: groups.Count > 1);
    });

    // The groups of a target's when: one map, a list of maps (anything else in the list kept as an empty group), or none.
    private static List<JsonObject> Read(JsonObject target) => ProfileNodes.Get(target, Key) switch
    {
        JsonObject one => [(JsonObject)one.DeepClone()],
        JsonArray list => [.. list.Select(g => g is JsonObject group ? (JsonObject)group.DeepClone() : new JsonObject())],
        _ => [],
    };

    // One group: the map form (left out when empty and nothing else asks to keep it); two or more: the list form.
    private static void Write(JsonObject target, List<JsonObject> groups, bool keepEmpty)
    {
        if (groups.Count > 1)
        {
            ProfileNodes.Set(target, Key, new JsonArray([.. groups.Select(g => (JsonNode?)g)]));
        }
        else if (groups.Count == 1 && (groups[0].Count > 0 || keepEmpty))
        {
            ProfileNodes.Set(target, Key, groups[0]);
        }
        else
        {
            ProfileNodes.Remove(target, Key);
        }
    }
}

/// <summary>One group of a target's <c>when</c>: parameters a run must all have had.</summary>
public sealed partial class WhenGroup : ObservableObject
{
    private readonly WhenEditor _when;

    internal WhenGroup(WhenEditor when, int index, int count)
    {
        _when = when;
        Index = index;
        Count = count;
        Parameters = new ParameterList(change => when.WriteGroup(index, change), "when");
    }

    public int Index { get; }

    public int Count { get; }

    /// <summary>The group's heading: "Counts a run when" for the first, "or when" after it (the rows all hold).</summary>
    public string Title => Index == 0 ? "Counts a run when" : "or when";

    /// <summary>Whether it can be removed (one of two or more).</summary>
    public bool CanRemove => Count > 1;

    public ParameterList Parameters { get; }

    [RelayCommand]
    public void Remove() => _when.Remove(Index);
}
