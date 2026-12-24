using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>
/// The branch a tag's commit is on: typed or picked from the repository's branches, in the order the dialog gives. A name the
/// list does not hold is read alone when the list was cut, once typing pauses.
/// </summary>
public sealed partial class TagBranchField : ObservableObject, IDisposable
{
    /// <summary>The most branches listed at once; typing narrows them.</summary>
    public const int MaxListed = 100;

    private readonly TagReads _reads;
    private readonly TimeProvider _time;
    private readonly Func<IEnumerable<string>, IReadOnlyList<string>> _order;
    private readonly Action _changed;
    private readonly SelectionLoad _list = new();
    private readonly SelectionLoad _one = new();
    private readonly Dictionary<string, string> _tips = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _names = [];
    private bool _isAll;
    private string? _notThere;

    public TagBranchField(TagReads reads, string start, Func<IEnumerable<string>, IReadOnlyList<string>> order, TimeProvider time, Action changed)
    {
        _reads = reads ?? throw new ArgumentNullException(nameof(reads));
        _order = order ?? throw new ArgumentNullException(nameof(order));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Text = start ?? string.Empty;
        _list.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        _one.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDropDownOpen { get; set; }

    public ObservableCollection<PickOption> Matches { get; } = [];

    /// <summary>The branch named, when it exists. A name that another one begins with counts once typing pauses.</summary>
    public string? Branch { get; private set; }

    /// <summary>Its newest commit when it was read.</summary>
    public string? Tip => Branch is { } branch ? _tips[branch] : null;

    public bool IsLoading => _list.IsLoading || _one.IsLoading;

    public string? Warning => IsDropDownOpen || IsLoading || Branch is not null || Text.Trim().Length == 0 ? null
        : _list.Error ?? _one.Error ?? (_names.Count > 0 ? $"There is no branch {Text.Trim()}. A branch's name is matched exactly, capitals too." : null);

    /// <summary>The branches read, in the dialog's order.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Whether it is known that there is no branch <paramref name="name"/>.</summary>
    public bool IsMissing(string name) => _names.Count > 0 && !_tips.ContainsKey(name) && (_isAll || _notThere == name);

    /// <summary>Why no branch is chosen, or null when one is.</summary>
    public string? Problem => Branch is not null ? null : IsLoading ? "Reading the branches…" : _isAll && _names.Count == 0 ? "The repository has no branch yet: there is nothing to tag."
        : Text.Trim().Length == 0 ? "Choose a branch." : Warning ?? "Choose a branch that exists.";

    /// <summary>Reads the branches: one request.</summary>
    public void Load() => _list.Start(
        _reads.BranchesAsync,
        read =>
        {
            foreach (var (name, tip) in read.Tips)
            {
                _tips[name] = tip;
            }

            _names = _order(read.Tips.Keys);
            _isAll = read.IsAll;
            Refilter();
            Take(TimeSpan.Zero);
        },
        "Could not read the branches");

    /// <summary>Names a branch as a whole: nothing more is waited for.</summary>
    public void Choose(string name)
    {
        Text = name;
        Take(TimeSpan.Zero);
    }

    /// <summary>Keeps where the branch is now: it moved since it was read.</summary>
    public void Moved(string branch, string tip) => _tips[branch] = tip;

    public async Task WhenLoadedAsync()
    {
        await _list.Loaded;
        await _one.Loaded;
    }

    public void Dispose()
    {
        _list.Dispose();
        _one.Dispose();
    }

    partial void OnTextChanged(string value) => Take(TagCommitPicker.Pause);

    private void Take(TimeSpan pause)
    {
        var name = Text.Trim();
        var isThere = _tips.ContainsKey(name);
        var mayGoOn = isThere && pause > TimeSpan.Zero && name != Branch
            && _names.Any(n => n.Length > name.Length && n.StartsWith(name, StringComparison.Ordinal));
        Branch = isThere && !mayGoOn ? name : null;
        _one.Stop();
        if (mayGoOn || (!isThere && _names.Count > 0 && !_isAll && name.Length > 0))
        {
            _one.Start(
                async ct =>
                {
                    await Task.Delay(pause, _time, ct);
                    return _tips.GetValueOrDefault(name) ?? await _reads.TipAsync(name, ct);
                },
                tip =>
                {
                    if (tip is null)
                    {
                        _notThere = name;
                    }
                    else
                    {
                        (_tips[name], Branch) = (tip, name);
                    }

                    Changed();
                },
                $"Could not read {name}");
        }

        Changed();
    }

    partial void OnQueryChanged(string value) => Refilter();

    partial void OnIsDropDownOpenChanged(bool value) => OnPropertyChanged(nameof(Warning));

    private void Refilter()
    {
        Matches.Clear();
        foreach (var name in _names.Where(n => Query.Trim().Length == 0 || n.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase)).Take(MaxListed))
        {
            Matches.Add(new PickOption(name, name));
        }
    }

    private void Changed()
    {
        OnPropertyChanged(string.Empty);
        _changed?.Invoke();
    }
}
