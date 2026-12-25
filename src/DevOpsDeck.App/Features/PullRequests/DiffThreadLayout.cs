using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A thread as a file's diff shows it: the Comments tab's <see cref="ThreadRow"/> (the same object, so its comments,
/// whether it is expanded and whether it is selected are shared), where it is, and whether a resolved thread is folded to
/// one line (<see cref="IsCollapsed"/>: "Resolved · Noor Sample · 2 comments", a click opens it). Kept by thread id while
/// the file is shown, so a reload keeps the fold and the drawn control.
/// </summary>
public sealed partial class DiffThreadItem : ObservableObject
{
    public DiffThreadItem(ThreadRow thread)
    {
        Thread = thread ?? throw new ArgumentNullException(nameof(thread));
        IsCollapsed = !thread.IsUnresolved;
        Thread.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ThreadRow.Thread))
            {
                OnPropertyChanged(nameof(CollapsedText));
            }
        };
    }

    /// <summary>The thread, as the Comments tab shows it.</summary>
    public ThreadRow Thread { get; }

    [ObservableProperty]
    public partial DiffThreadPlace Place { get; set; }

    /// <summary>
    /// On a thread above the rows, where it is: <c>On the file</c>, <c>Line 12 in iteration 1</c>, <c>Line 80, past the end
    /// of this version</c>; null under a line.
    /// </summary>
    [ObservableProperty]
    public partial string? PlaceText { get; set; }

    /// <summary>A resolved thread starts folded to one line; a click (or Enter on it) opens it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial bool IsCollapsed { get; set; }

    public bool IsOpen => !IsCollapsed;

    /// <summary>The folded line: <c>Resolved · Noor Sample · 2 comments</c>.</summary>
    public string CollapsedText
    {
        get
        {
            var comments = Thread.Thread.Comments;
            var count = comments.Count == 1 ? "1 comment" : $"{comments.Count.ToString(CultureInfo.InvariantCulture)} comments";
            return comments is [{ } first, ..] ? $"{Thread.StatusText} · {first.Author} · {count}" : $"{Thread.StatusText} · {count}";
        }
    }

    [RelayCommand]
    public void ToggleCollapsed() => IsCollapsed = !IsCollapsed;
}

/// <summary>The heading above the threads on an earlier version of the file.</summary>
/// <param name="Text">Its text.</param>
public sealed record DiffThreadHeading(string Text);

/// <summary>What a file's diff draws for its threads: the annotations between rows, the lines they cover, and their order.</summary>
/// <param name="Annotations">Each thread under its row on its side, and above the first row the file's and the earlier ones.</param>
/// <param name="Highlights">The lines each thread under a line covers; the selected one's characters too.</param>
/// <param name="Order">The threads in the order they show, top to bottom (Shift+J and Shift+K go along it).</param>
/// <param name="Rows">The row each thread follows (-1: above the first row).</param>
public sealed record DiffThreadLayout(
    IReadOnlyList<DiffAnnotation> Annotations,
    IReadOnlyList<DiffHighlight> Highlights,
    IReadOnlyList<DiffThreadItem> Order,
    IReadOnlyDictionary<int, int> Rows)
{
    public static DiffThreadLayout Empty { get; } = new([], [], [], new Dictionary<int, int>());

    /// <summary>
    /// Places <paramref name="items"/> (the file's threads shown) in <paramref name="layout"/>: the file's threads first
    /// above the rows, then the earlier ones under their heading, then each under its last line, ordered by row, side
    /// (left first) and id. <paramref name="selected"/> gets its characters shaded.
    /// </summary>
    public static DiffThreadLayout Place(DiffLayout layout, ChangedFile file, int latestIteration, IReadOnlyList<DiffThreadItem> items, ThreadRow? selected, bool linesUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(items);
        var onFile = new List<DiffThreadItem>();
        var earlier = new List<DiffThreadItem>();
        var onLines = new List<(DiffThreadItem Item, int Row, int FirstRow)>();
        foreach (var item in items.OrderBy(i => i.Thread.Id))
        {
            var thread = item.Thread.Thread;
            var place = DiffThreads.Classify(thread, file, latestIteration, linesUnknown);
            var row = -1;
            var firstRow = -1;
            if (place == DiffThreadPlace.Line && thread.Anchor is { } anchor)
            {
                row = layout.RowOf(new DiffPosition(anchor.Side, anchor.EndLine));
                firstRow = layout.RowOf(new DiffPosition(anchor.Side, anchor.StartLine));
                if (row < 0)
                {
                    place = DiffThreadPlace.Earlier;
                }
            }

            item.Place = place;
            item.PlaceText = DiffThreads.PlaceText(place, thread, file, latestIteration, linesUnknown);
            switch (place)
            {
                case DiffThreadPlace.File:
                    onFile.Add(item);
                    break;
                case DiffThreadPlace.Earlier:
                    earlier.Add(item);
                    break;
                case DiffThreadPlace.Line:
                    onLines.Add((item, row, firstRow < 0 || firstRow > row ? row : firstRow));
                    break;
            }
        }

        var annotations = new List<DiffAnnotation>();
        var order = new List<DiffThreadItem>();
        var rows = new Dictionary<int, int>();
        foreach (var item in onFile)
        {
            annotations.Add(new DiffAnnotation(item, -1, null));
            order.Add(item);
            rows[item.Thread.Id] = -1;
        }

        if (earlier.Count > 0)
        {
            annotations.Add(new DiffAnnotation(file.Since is null ? EarlierHeadingItem : NotComparedHeadingItem, -1, null));
            foreach (var item in earlier)
            {
                annotations.Add(new DiffAnnotation(item, -1, null));
                order.Add(item);
                rows[item.Thread.Id] = -1;
            }
        }

        var highlights = new List<DiffHighlight>();
        foreach (var (item, row, firstRow) in onLines.OrderBy(l => l.Row).ThenBy(l => l.Item.Thread.Thread.Anchor!.Side).ThenBy(l => l.Item.Thread.Id))
        {
            var anchor = item.Thread.Thread.Anchor!;
            annotations.Add(new DiffAnnotation(item, row, anchor.Side));
            order.Add(item);
            rows[item.Thread.Id] = row;
            var isSelected = ReferenceEquals(item.Thread, selected);
            highlights.Add(new DiffHighlight(
                firstRow,
                row,
                anchor.Side,
                isSelected,
                isSelected ? Math.Max(0, anchor.StartOffset - 1) : -1,
                isSelected ? Math.Max(0, anchor.EndOffset - 1) : -1));
        }

        return new DiffThreadLayout(annotations, highlights, order, rows);
    }

    /// <summary>The same heading in "Since my last review", where such a thread's line may only be outside the comparison.</summary>
    public static DiffThreadHeading NotComparedHeadingItem { get; } = new("Not on a line of this comparison");

    /// <summary>The one heading item (its control is kept while it shows).</summary>
    public static DiffThreadHeading EarlierHeadingItem { get; } = new(DiffThreads.EarlierHeading);
}
