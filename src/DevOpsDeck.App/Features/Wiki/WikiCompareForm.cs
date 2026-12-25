using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>One place where the page was changed by one or both.</summary>
public sealed partial class WikiComparePlace : ObservableObject
{
    private readonly Action _changed;

    internal WikiComparePlace(MergePart part, string heading, string who, Action changed)
    {
        _changed = changed;
        Part = part;
        Heading = heading;
        TheirHeading = $"{who} wrote";
        var before = string.Join('\n', part.Base);
        var mine = part.IsMine ? Lines(before, part.Base, part.Mine) : [];
        var theirs = part.IsTheirs ? Lines(before, part.Base, part.Theirs) : [];
        (Mine, Theirs) = ([.. mine.Take(WikiChangesForm.MaxLines)], [.. theirs.Take(WikiChangesForm.MaxLines)]);
        MoreText = Math.Max(mine.Count, theirs.Count) > WikiChangesForm.MaxLines ? $"Only the first {WikiChangesForm.MaxLines} lines of each are shown." : null;
        KeptText = part.IsTouching ? null : part.IsMine ? "Yours, kept" : $"{who}'s, kept";
        IsSame = part.IsTouching && part.Mine.SequenceEqual(part.Theirs);
        TheirNote = part.IsTouching && Theirs.Count == 0 ? $"{who}'s version does not have this change." : null;
        Choice = IsSame ? MergeChoice.Theirs : null;
    }

    public MergePart Part { get; }

    public string Heading { get; }

    /// <summary>Why nothing is to be chosen here, or null.</summary>
    public string? KeptText { get; }

    public string TheirHeading { get; }

    /// <summary>That their text is as it was before here, where the person chooses all the same; null else.</summary>
    public string? TheirNote { get; }

    /// <summary>What the person changed here.</summary>
    public IReadOnlyList<ChangedLine> Mine { get; }

    /// <summary>What the other one did.</summary>
    public IReadOnlyList<ChangedLine> Theirs { get; }

    /// <summary>That lines are left out, or null.</summary>
    public string? MoreText { get; }

    public bool HasMine => Mine.Count > 0;

    public bool HasTheirs => Theirs.Count > 0;

    /// <summary>Both changed it.</summary>
    public bool IsTouching => Part.IsTouching;

    /// <summary>Both wrote the very same.</summary>
    public bool IsSame { get; }

    /// <summary>The person says what becomes of it.</summary>
    public bool IsToChoose => IsTouching && !IsSame;

    /// <summary>Whether both can stand there, one after the other.</summary>
    public bool CanKeepBoth => IsToChoose && HasTheirs && Part.Mine.Count > 0 && Part.Theirs.Count > 0;

    /// <summary>What becomes of it; null: not chosen yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepsMine), nameof(KeepsTheirs), nameof(KeepsBoth))]
    public partial MergeChoice? Choice { get; set; }

    public bool KeepsMine
    {
        get => Choice == MergeChoice.Mine;
        set => Choose(value, MergeChoice.Mine);
    }

    public bool KeepsTheirs
    {
        get => Choice == MergeChoice.Theirs;
        set => Choose(value, MergeChoice.Theirs);
    }

    public bool KeepsBoth
    {
        get => Choice == MergeChoice.Both;
        set => Choose(value, MergeChoice.Both);
    }

    partial void OnChoiceChanged(MergeChoice? value) => _changed();

    // A radio button that is switched off says nothing about what was chosen instead.
    private void Choose(bool isOn, MergeChoice choice)
    {
        if (isOn)
        {
            Choice = choice;
        }
    }

    private static IReadOnlyList<ChangedLine> Lines(string before, IReadOnlyList<string> was, IReadOnlyList<string> now) =>
        was.Count == 0 ? [.. now.Select(l => new ChangedLine(true, l))]
        : now.Count == 0 ? [.. was.Select(l => new ChangedLine(false, l))]
        : TextChanges.Between(before, string.Join('\n', now)).Lines;
}

/// <summary>Two texts of a page, place by place: what only one changed is kept, and where both did the person chooses. Nothing is sent.</summary>
public sealed class WikiCompareForm : ActionForm
{
    private readonly LineMerge _merge;
    private readonly string _subject;

    public WikiCompareForm(string subject, LineMerge merge, string who)
    {
        ArgumentNullException.ThrowIfNull(merge);
        (_subject, _merge) = (subject, merge);
        var changes = merge.Changes;
        Places = [.. changes.Select((p, i) => new WikiComparePlace(p, $"Place {i + 1} of {changes.Count}", who, ChoicesChanged))];
    }

    public IReadOnlyList<WikiComparePlace> Places { get; }

    public override IReadOnlyList<WriteRequest> Requests => [];

    public override string Subject => _subject;

    public override string? Problem => Places.Count(p => p.IsTouching && p.Choice is null) switch
    {
        0 => null,
        1 => "Choose what to keep in one place.",
        var left => $"Choose what to keep in {left} places.",
    };

    /// <summary>The text as chosen; its lines end with a line feed.</summary>
    public string Text => _merge.Text(part => Places.First(p => ReferenceEquals(p.Part, part)).Choice!.Value);

    /// <summary><c>mine</c>, <c>theirs</c> or <c>both</c>: that, wherever something is to be chosen (<c>--action fill:</c>).</summary>
    public override bool Fill(string name)
    {
        if (!Enum.TryParse<MergeChoice>(name, ignoreCase: true, out var choice))
        {
            return false;
        }

        foreach (var place in Places.Where(p => p.IsTouching))
        {
            place.Choice = choice;
        }

        return true;
    }

    protected override Task SendCoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
