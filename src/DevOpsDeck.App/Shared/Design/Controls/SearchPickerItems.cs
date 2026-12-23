using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The items behind a <see cref="SearchPicker"/>: every item in <see cref="All"/>, and in <see cref="Matches"/> those
/// whose text contains <see cref="Query"/> anywhere, ignoring case (so <c>åland</c> finds <c>Åland Team</c>). A plain
/// class with no Avalonia types: a view model owns one per picker, and tests drive it directly.
/// </summary>
/// <typeparam name="T">The item type.</typeparam>
public sealed partial class SearchPickerItems<T> : ObservableObject
{
    private readonly Func<T, string> _text;

    public SearchPickerItems(Func<T, string> text)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        All.CollectionChanged += OnAllChanged;
    }

    /// <summary>Every item, in the order shown.</summary>
    public ObservableCollection<T> All { get; } = [];

    /// <summary>The items that match <see cref="Query"/>, in the order of <see cref="All"/>.</summary>
    public ObservableCollection<T> Matches { get; } = [];

    /// <summary>What was typed in the picker; empty shows everything.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    partial void OnQueryChanged(string value) => Refilter();

    private void OnAllChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refilter();

    private void Refilter()
    {
        var matching = All.Where(item => SearchPickerMatch.IsMatch(_text(item), Query)).ToList();
        if (matching.SequenceEqual(Matches))
        {
            return;
        }

        Matches.Clear();
        foreach (var item in matching)
        {
            Matches.Add(item);
        }
    }
}

/// <summary>The match rule of <see cref="SearchPickerItems{T}"/>.</summary>
public static class SearchPickerMatch
{
    /// <summary>Whether <paramref name="text"/> contains <paramref name="query"/>, ignoring case; an empty query matches.</summary>
    public static bool IsMatch(string? text, string? query) =>
        string.IsNullOrWhiteSpace(query) || (text ?? string.Empty).Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
}
