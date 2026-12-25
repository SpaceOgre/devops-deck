using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

            if (comment.Likes.Count > 0)
            {
                top.Children.Add(Ui.Row(Sizes.SmallGap, Ui.Icon("Icon.Like", Sizes.SmallIcon), Ui.Small(Ui.Count(comment.Likes.Count))).Named($"{comment.Likes.Count} likes"));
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
        var view = new MarkdownView
        {
            Images = pictures is null ? session.Images : pictures,
            Addresses = pictures,
            Mentions = mentions,
            LinkCommand = new Run<Uri>(shell.OpenLink),
            Own = new MentionLines(mentions, open),
            Markdown = text,
        };

        // A finger that moves scrolls (a gesture sees handled moves too); the viewer would select the text under it.
        view.AddHandler(InputElement.PointerMovedEvent, (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
        return view;
    }

    /// <summary>The screen of what a text mentions.</summary>
    internal static Screen ScreenOf(MarkdownMention mention) =>
        mention.Kind == MentionKind.PullRequest ? new PullRequestScreen(mention.Id) : new WorkItemScreen(mention.Id);
}
