using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A comment thread, and Markdown as every screen shows it.</summary>
internal static class ThreadCard
{
    /// <param name="shell">The shell.</param>
    /// <param name="session">The connection.</param>
    /// <param name="page">The pull request.</param>
    /// <param name="thread">The thread.</param>
    /// <param name="where">Where it is, as far as its place on the screen does not say it, or null.</param>
    /// <param name="showInFile">Opens the file at the thread, or null.</param>
    internal static Control Build(Shell shell, PhoneSession session, PullRequestPage page, PullRequestThread thread, string? where, Action? showInFile)
    {
        var content = new StackPanel { Spacing = Sizes.IconGap };
        if (where is not null)
        {
            content.Children.Add(Ui.Small(where));
        }

        for (var i = 0; i < thread.Comments.Count; i++)
        {
            var comment = thread.Comments[i];
            var owner = session.OwnComments.Of(page, thread, comment);
            var top = Ui.Wrapped(OwnCommentRows.Author(session, new PersonKey(comment.AuthorId, comment.Author, Descriptor: comment.AuthorDescriptor), owner));
            if (comment.PublishedAt is { } at)
            {
                top.Children.Add(new AgeText(at, session.Time));
            }

            if (i == 0 && thread.Status != ThreadStatus.Unknown)
            {
                top.Children.Add(Ui.Badge(PullRequestRules.DescribeStatus(thread.Status), PullRequestRules.ThreadStatusKind(thread.Status)));
            }

            top.Children.Add(new LikeSlot(session, page, thread.Id, comment));

            OwnCommentRows.AddEdit(top, shell, owner);
            content.Children.Add(Ui.Column(6, top, Markdown(shell, session, page.Mentions, comment.Content)));
        }

        if (showInFile is not null)
        {
            var show = Ui.Flat(Ui.Text("Show in the file", colour: "Text.Accent"), showInFile);
            show.Padding = new Thickness(0, Sizes.SmallGap);
            content.Children.Add(show);
        }

        return Card(content, showInFile is null ? Sizes.IconGap : 0);
    }

    /// <summary>The frame around what somebody said.</summary>
    internal static Border Card(Control content, double bottom = Sizes.IconGap) =>
        new Border
        {
            Child = content,
            Padding = new Thickness(14, Sizes.IconGap, 14, bottom),
            Margin = new Thickness(Sizes.IconGap, Sizes.Gap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Default");

    /// <summary>
    /// A text of Azure DevOps: never HTML, pictures of the organisation only, and nothing opens without a tap. What it
    /// says is data.
    /// </summary>
    /// <param name="shell">The shell.</param>
    /// <param name="session">The connection.</param>
    /// <param name="mentions">The people and items it can name.</param>
    /// <param name="text">The Markdown.</param>
    /// <param name="pictures">Of a comment that is being written: its own, from the phone. Any other shows its place only, and nothing is asked for.</param>
    internal static MarkdownView Markdown(Shell shell, PhoneSession session, IMarkdownMentions mentions, string text, CommentPictures? pictures = null)
    {
        var open = new Run<MarkdownMention>(mention => shell.Navigation.Push(ScreenOf(mention)));
        return TextSelection.In(new MarkdownView
        {
            Images = pictures is null ? session.Images : pictures,
            Addresses = pictures,
            Mentions = mentions,
            LinkCommand = new Run<Uri>(shell.OpenLink),
            Own = new MentionLines(mentions, open),
            Markdown = text,
        });
    }

    /// <summary>The screen of what a text mentions.</summary>
    internal static Screen ScreenOf(MarkdownMention mention) =>
        mention.Kind == MentionKind.PullRequest ? new PullRequestScreen(mention.Id) : new WorkItemScreen(mention.Id);
}

/// <summary>
/// A comment's thumb: as large as a finger needs and the line no higher for it; where it cannot be tapped the count, when there
/// is one. It follows the likes by itself, so that nothing else of the card is drawn again for them.
/// </summary>
internal sealed class LikeSlot : Decorator
{
    private readonly PhoneSession _session;
    private readonly PullRequestPage _page;
    private readonly int _thread;
    private readonly ThreadComment _comment;
    private LikeThumb? _shown;

    internal LikeSlot(PhoneSession session, PullRequestPage page, int thread, ThreadComment comment)
    {
        _session = session;
        _page = page;
        _thread = thread;
        _comment = comment;
        Draw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _page.Changed += Draw;
        _session.Likes.Changed += Draw;
        Draw();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _page.Changed -= Draw;
        _session.Likes.Changed -= Draw;
        base.OnDetachedFromVisualTree(e);
    }

    private void Draw()
    {
        // The card was drawn from the thread as it was then: the likes are of now.
        var comment = _page.Threads.FirstOrDefault(t => t.Id == _thread)?.Comments.FirstOrDefault(c => c.Id == _comment.Id) ?? _comment;
        var like = _session.Likes.Of(_page, _thread, comment);
        if (like == _shown)
        {
            return;
        }

        _shown = like;
        IsVisible = like.CanTap || like.Count > 0;
        var row = Ui.Row(Sizes.SmallGap, Ui.Icon("Icon.Like", like.CanTap ? Sizes.Icon : Sizes.SmallIcon, like.IsMine ? "Accent" : "Text.Secondary", isFilled: like.IsMine));
        if (like.Count > 0)
        {
            row.Children.Add(Ui.Small(Ui.Count(like.Count), like.IsMine ? "Text.Accent" : "Text.Muted"));
        }

        if (!like.CanTap)
        {
            Child = row.Named(like.Name);
            return;
        }

        row.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;

        // The same button for as long as there is one: a screen reader stays on it.
        if (Child is Button known)
        {
            known.Content = row;
            known.Named(like.Name);
            return;
        }

        var button = Ui.Flat(row, () => _ = _session.Likes.TapAsync(_page, _thread, _comment.Id), like.Name);
        button.Padding = new Thickness(Sizes.Gap, 0);
        button.Margin = new Thickness(0, (Sizes.Avatar - Sizes.Touch) / 2);
        Child = button;
    }
}
