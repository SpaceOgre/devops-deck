using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>One item of a <see cref="CheckListPicker"/>: its text and whether it is ticked.</summary>
public sealed partial class CheckListItem : ObservableObject
{
    private readonly CheckListItems _owner;

    internal CheckListItem(CheckListItems owner, object key, string text, bool isChecked)
    {
        _owner = owner;
        Key = key;
        Text = text;
        _isChecked = isChecked;
    }

    /// <summary>What the owner knows the item by (a pipeline's id).</summary>
    public object Key { get; }

    /// <summary>What the list shows, and what typing matches.</summary>
    [ObservableProperty]
    public partial string Text { get; internal set; }

    private bool _isChecked;

    /// <summary>Whether it is ticked; a tick by the user raises <see cref="CheckListItems.Changed"/>.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                _owner.OnItemChanged();
            }
        }
    }

    internal void SetQuietly(bool value) => SetProperty(ref _isChecked, value, nameof(IsChecked));
}

/// <summary>
/// The items behind a <see cref="CheckListPicker"/>: every item in <see cref="All"/>, in <see cref="Matches"/> those
/// whose text contains <see cref="Query"/> (the <see cref="SearchPickerMatch"/> rule), and commands that tick or untick
/// the items shown or tick them all. A user's change raises <see cref="Changed"/> once (a command that changes several
/// items raises it once); <see cref="Set"/>, the owner's, raises nothing. No Avalonia types: a view model owns one per
/// picker, and tests drive it directly.
/// </summary>
public sealed partial class CheckListItems : ObservableObject
{
    private int _quiet;
    private bool _changedWhileQuiet;

    /// <summary>Raised after the user ticked or unticked one or more items.</summary>
    public event EventHandler? Changed;

    /// <summary>Every item, in the order shown.</summary>
    public ObservableCollection<CheckListItem> All { get; } = [];

    /// <summary>The items that match <see cref="Query"/>, in the order of <see cref="All"/>.</summary>
    public ObservableCollection<CheckListItem> Matches { get; } = [];

    /// <summary>What was typed in the picker's box; empty shows everything.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>How many items there are.</summary>
    public int Count => All.Count;

    /// <summary>How many are ticked.</summary>
    public int CheckedCount => All.Count(i => i.IsChecked);

    /// <summary>Whether a query hides some items (the tick and untick commands then name "shown").</summary>
    public bool IsFiltered => Matches.Count != All.Count;

    /// <summary>
    /// Replaces the items with <paramref name="items"/> (key, text, ticked), keeping each item already there by key, so a
    /// list that refreshes keeps its rows. Raises no <see cref="Changed"/>.
    /// </summary>
    public void Set(IEnumerable<(object Key, string Text, bool IsChecked)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var byKey = All.ToDictionary(i => i.Key);
        var next = new List<CheckListItem>();
        foreach (var (key, text, isChecked) in items)
        {
            if (byKey.TryGetValue(key, out var item))
            {
                item.Text = text;
                item.SetQuietly(isChecked);
            }
            else
            {
                item = new CheckListItem(this, key, text, isChecked);
            }

            next.Add(item);
        }

        if (!next.SequenceEqual(All))
        {
            All.Clear();
            foreach (var item in next)
            {
                All.Add(item);
            }
        }

        Refilter();
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CheckedCount));
    }

    /// <summary>Ticks every item shown (all of them without a query).</summary>
    [RelayCommand]
    public void TickShown() => SetAll(Matches, true);

    /// <summary>Unticks every item shown.</summary>
    [RelayCommand]
    public void UntickShown() => SetAll(Matches, false);

    /// <summary>Ticks every item, shown or not.</summary>
    [RelayCommand]
    public void TickAll() => SetAll(All, true);

    internal void OnItemChanged()
    {
        OnPropertyChanged(nameof(CheckedCount));
        if (_quiet > 0)
        {
            _changedWhileQuiet = true;
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnQueryChanged(string value) => Refilter();

    private void SetAll(IEnumerable<CheckListItem> items, bool value)
    {
        _quiet++;
        try
        {
            foreach (var item in items.ToList())
            {
                item.IsChecked = value;
            }
        }
        finally
        {
            _quiet--;
        }

        if (_quiet == 0 && _changedWhileQuiet)
        {
            _changedWhileQuiet = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Refilter()
    {
        var matching = All.Where(item => SearchPickerMatch.IsMatch(item.Text, Query)).ToList();
        if (!matching.SequenceEqual(Matches))
        {
            Matches.Clear();
            foreach (var item in matching)
            {
                Matches.Add(item);
            }
        }

        OnPropertyChanged(nameof(IsFiltered));
    }
}
