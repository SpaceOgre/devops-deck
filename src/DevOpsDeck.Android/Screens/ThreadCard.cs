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

            if (Likes(shell, session, page, thread.Id, comment) is { } likes)
            {
                top.Children.Add(likes);
            }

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

    // The thumb, as large as a finger needs and the line no higher for it; where it cannot be tapped the count, when there is one.
    private static Control? Likes(Shell shell, PhoneSession session, PullRequestPage page, int thread, ThreadComment comment)
    {
        // A card in a file is drawn from the thread as it was when the file was read: the likes are of now.
        comment = page.Threads.FirstOrDefault(t => t.Id == thread)?.Comments.FirstOrDefault(c => c.Id == comment.Id) ?? comment;
        var like = session.Likes.Of(page, comment);
        if (!like.CanTap && like.Count == 0)
        {
            return null;
        }

        var row = Ui.Row(Sizes.SmallGap, Ui.Icon("Icon.Like", like.CanTap ? Sizes.Icon : Sizes.SmallIcon, like.IsMine ? "Accent" : "Text.Secondary", isFilled: like.IsMine));
        if (like.Count > 0)
        {
            row.Children.Add(Ui.Small(Ui.Count(like.Count), like.IsMine ? "Text.Accent" : "Text.Muted"));
        }

        if (!like.CanTap)
        {
            return row.Named(like.Name);
        }

        row.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        var button = Ui.Flat(row, () => _ = session.Likes.TapAsync(page, thread, comment.Id), like.Name);
        button.Padding = new Thickness(Sizes.Gap, 0);
        button.Margin = new Thickness(0, (Sizes.Avatar - Sizes.Touch) / 2);
        return button;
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
