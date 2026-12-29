using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One comment of a discussion as its own unit: the author line (avatar, name, age) over the comment's body
/// (<see cref="ContentControl.Content"/>, usually a <see cref="MarkdownView"/>). A reply (<see cref="IsReply"/>,
/// pseudo-class <c>:reply</c>) is indented along a thin vertical rule in <c>Border.Subtle</c> (<c>Edge.ReplyRule</c>,
/// <c>Inset.Reply</c>), so a thread's first comment and its replies read apart; the list that holds the comments spaces
/// them <c>Space.Comment</c> apart, more than the author line is from its text (<c>Space.1</c>). Without an
/// <see cref="Author"/> there is no author line (a "3 earlier replies" line on the rule). Knows nothing of pull requests:
/// any slice's discussion can use it (the pull request threads do, on the Comments tab and in a diff's bands).
/// <para>
/// Likes: with a <see cref="LikeCommand"/> the author line ends in a thumb (<c>Icon.Like</c>) and the count. It shows when
/// <see cref="LikeCount"/> is above 0; on a comment without likes it shows only while the comment is hovered or holds the
/// focus (it stays reachable by Tab: hidden by opacity, not removed). <see cref="IsLikedByMe"/> marks it (pseudo-class
/// <c>:liked</c>: the <c>Surface.Selected</c> fill under <c>Text.Primary</c>, not colour alone), and
/// <see cref="LikesToolTip"/> names who liked it. Without a command (work item comments) there is no thumb.
/// </para>
/// <para>
/// Face: a <see cref="Face"/> control ends the author line, hidden in the same way until the comment is hovered or holds the
/// focus, or while <see cref="IsFaceOpen"/> (<c>:face-open</c>).
/// </para>
/// <para>
/// Edit: with an <see cref="EditCommand"/> (pseudo-class <c>:editable</c>) a pencil shows before the thumb, hidden in the same way until the comment is
/// hovered or holds the focus. With <see cref="IsEditOff"/> (<c>:edit-off</c>) it looks off and <see cref="EditToolTip"/> says why; it still
/// takes the focus and a press, which the command answers with the reason, so the keyboard and a screen reader get it too.
/// </para>
/// </summary>
public class CommentBlock : ContentControl
{
    public static readonly StyledProperty<PersonKey?> PersonProperty =
        AvaloniaProperty.Register<CommentBlock, PersonKey?>(nameof(Person));

    public static readonly StyledProperty<string?> AuthorProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(Author));

    public static readonly StyledProperty<string?> AgeProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(Age));

    public static readonly StyledProperty<string?> AgeToolTipProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(AgeToolTip));

    public static readonly StyledProperty<bool> IsReplyProperty =
        AvaloniaProperty.Register<CommentBlock, bool>(nameof(IsReply));

    public static readonly StyledProperty<int> LikeCountProperty =
        AvaloniaProperty.Register<CommentBlock, int>(nameof(LikeCount));

    public static readonly StyledProperty<bool> IsLikedByMeProperty =
        AvaloniaProperty.Register<CommentBlock, bool>(nameof(IsLikedByMe));

    public static readonly StyledProperty<string?> LikesToolTipProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(LikesToolTip));

    public static readonly StyledProperty<ICommand?> LikeCommandProperty =
        AvaloniaProperty.Register<CommentBlock, ICommand?>(nameof(LikeCommand));

    public static readonly StyledProperty<object?> LikeCommandParameterProperty =
        AvaloniaProperty.Register<CommentBlock, object?>(nameof(LikeCommandParameter));

    public static readonly StyledProperty<ICommand?> EditCommandProperty =
        AvaloniaProperty.Register<CommentBlock, ICommand?>(nameof(EditCommand));

    public static readonly StyledProperty<object?> EditCommandParameterProperty =
        AvaloniaProperty.Register<CommentBlock, object?>(nameof(EditCommandParameter));

    public static readonly StyledProperty<string?> EditToolTipProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(EditToolTip));

    public static readonly StyledProperty<bool> IsEditOffProperty =
        AvaloniaProperty.Register<CommentBlock, bool>(nameof(IsEditOff));

    public static readonly StyledProperty<string?> EditNameProperty =
        AvaloniaProperty.Register<CommentBlock, string?>(nameof(EditName));

    public static readonly StyledProperty<object?> FaceProperty =
        AvaloniaProperty.Register<CommentBlock, object?>(nameof(Face));

    public static readonly StyledProperty<bool> IsFaceOpenProperty =
        AvaloniaProperty.Register<CommentBlock, bool>(nameof(IsFaceOpen));

    /// <summary>A control at the end of the author line (a work item comment's face that opens the reactions); null: none.</summary>
    public object? Face
    {
        get => GetValue(FaceProperty);
        set => SetValue(FaceProperty, value);
    }

    /// <summary>What <see cref="Face"/> opened is open: it stays shown.</summary>
    public bool IsFaceOpen
    {
        get => GetValue(IsFaceOpenProperty);
        set => SetValue(IsFaceOpenProperty, value);
    }

    /// <summary>It cannot be edited here.</summary>
    public bool IsEditOff
    {
        get => GetValue(IsEditOffProperty);
        set => SetValue(IsEditOffProperty, value);
    }

    /// <summary>The pencil's name for a screen reader: what it is, and why it is off.</summary>
    public string? EditName
    {
        get => GetValue(EditNameProperty);
        private set => SetValue(EditNameProperty, value);
    }

    /// <summary>Edits it (a click on the pencil); null: no pencil.</summary>
    public ICommand? EditCommand
    {
        get => GetValue(EditCommandProperty);
        set => SetValue(EditCommandProperty, value);
    }

    /// <summary>The command's parameter (the comment's row).</summary>
    public object? EditCommandParameter
    {
        get => GetValue(EditCommandParameterProperty);
        set => SetValue(EditCommandParameterProperty, value);
    }

    /// <summary>The pencil's tooltip: what it does, or why it is off.</summary>
    public string? EditToolTip
    {
        get => GetValue(EditToolTipProperty);
        set => SetValue(EditToolTipProperty, value);
    }

    /// <summary>How many people liked it.</summary>
    public int LikeCount
    {
        get => GetValue(LikeCountProperty);
        set => SetValue(LikeCountProperty, value);
    }

    /// <summary>The signed-in user liked it: the thumb is marked.</summary>
    public bool IsLikedByMe
    {
        get => GetValue(IsLikedByMeProperty);
        set => SetValue(IsLikedByMeProperty, value);
    }

    /// <summary>The thumb's tooltip: who liked it.</summary>
    public string? LikesToolTip
    {
        get => GetValue(LikesToolTipProperty);
        set => SetValue(LikesToolTipProperty, value);
    }

    /// <summary>Likes it or removes the like (a click on the thumb); null: no thumb.</summary>
    public ICommand? LikeCommand
    {
        get => GetValue(LikeCommandProperty);
        set => SetValue(LikeCommandProperty, value);
    }

    /// <summary>The command's parameter (the comment's row).</summary>
    public object? LikeCommandParameter
    {
        get => GetValue(LikeCommandParameterProperty);
        set => SetValue(LikeCommandParameterProperty, value);
    }

    /// <summary>Who wrote it, for the avatar.</summary>
    public PersonKey? Person
    {
        get => GetValue(PersonProperty);
        set => SetValue(PersonProperty, value);
    }

    /// <summary>The author's name; null: no author line.</summary>
    public string? Author
    {
        get => GetValue(AuthorProperty);
        set => SetValue(AuthorProperty, value);
    }

    /// <summary>How long ago: <c>2h</c>.</summary>
    public string? Age
    {
        get => GetValue(AgeProperty);
        set => SetValue(AgeProperty, value);
    }

    /// <summary>When, as the age's tooltip.</summary>
    public string? AgeToolTip
    {
        get => GetValue(AgeToolTipProperty);
        set => SetValue(AgeToolTipProperty, value);
    }

    /// <summary>A reply after the discussion's first comment: indented along the rule.</summary>
    public bool IsReply
    {
        get => GetValue(IsReplyProperty);
        set => SetValue(IsReplyProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsReplyProperty)
        {
            PseudoClasses.Set(":reply", change.GetNewValue<bool>());
        }
        else if (change.Property == LikeCountProperty)
        {
            PseudoClasses.Set(":hasLikes", change.GetNewValue<int>() > 0);
        }
        else if (change.Property == IsLikedByMeProperty)
        {
            PseudoClasses.Set(":liked", change.GetNewValue<bool>());
        }
        else if (change.Property == LikeCommandProperty)
        {
            PseudoClasses.Set(":likable", change.GetNewValue<ICommand?>() is not null);
        }
        else if (change.Property == EditCommandProperty)
        {
            PseudoClasses.Set(":editable", change.GetNewValue<ICommand?>() is not null);
        }
        else if (change.Property == IsFaceOpenProperty)
        {
            PseudoClasses.Set(":face-open", change.GetNewValue<bool>());
        }
        else if (change.Property == IsEditOffProperty || change.Property == EditToolTipProperty)
        {
            PseudoClasses.Set(":edit-off", IsEditOff);
            EditName = IsEditOff ? $"Edit your comment: {EditToolTip}" : EditToolTip;
        }
    }
}
