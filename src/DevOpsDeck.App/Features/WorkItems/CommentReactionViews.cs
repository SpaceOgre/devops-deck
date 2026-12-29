using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One chip under a comment: a kind it has, with its count. Kept by kind, so a reload updates it in place and keeps the focus.</summary>
public sealed partial class ReactionChip(ReactionKind kind, ICommand toggle) : ObservableObject
{
    public ReactionKind Kind { get; } = kind;

    public string Emoji { get; } = CommentReactions.Emoji(kind);

    /// <summary>Gives it, or takes it back.</summary>
    public ICommand Toggle { get; } = toggle;

    [ObservableProperty]
    public partial string Count { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsMine { get; private set; }

    /// <summary>What a screen reader hears: <c>Thumb up, 3, one is yours</c>.</summary>
    [ObservableProperty]
    public partial string Spoken { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>Whether a click does anything: not where reactions cannot be given.</summary>
    [ObservableProperty]
    public partial bool CanPress { get; private set; }

    internal void Update(CommentReaction reaction, bool canPress)
    {
        var name = CommentReactions.Name(Kind);
        Count = reaction.Count.ToString(CultureInfo.InvariantCulture);
        IsMine = reaction.IsMine;
        CanPress = canPress;
        Spoken = CommentReactions.Spoken(reaction);
        ToolTip = !canPress ? name : reaction.IsMine ? $"{name}: take yours back" : $"{name}: add yours";
    }
}

/// <summary>One of the six in the face's box.</summary>
public sealed partial class ReactionChoice(ReactionKind kind, ICommand choose) : ObservableObject
{
    public ReactionKind Kind { get; } = kind;

    public string Emoji { get; } = CommentReactions.Emoji(kind);

    /// <summary>Gives it, or takes it back, and closes the box.</summary>
    public ICommand Choose { get; } = choose;

    [ObservableProperty]
    public partial bool IsMine { get; private set; }

    [ObservableProperty]
    public partial string Spoken { get; private set; } = CommentReactions.Name(kind);

    internal void Update(bool mine)
    {
        var name = CommentReactions.Name(Kind);
        IsMine = mine;
        Spoken = mine ? $"{name}, yours: take it back" : name;
    }
}
