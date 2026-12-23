using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The format of a work item's large text field or comment.</summary>
public enum WorkItemTextFormat
{
    Markdown,
    Html,
}

/// <summary>
/// One large text of a work item (a field or a comment) as the pane shows it: Markdown for <c>MarkdownView</c> (a
/// Markdown text as written, an HTML one translated by <see cref="HtmlMarkdown"/>), or plain text when the HTML could not
/// be translated (too long, or a failure), and a muted note when Azure DevOps did not say which format it is in.
/// </summary>
/// <param name="Markdown">What <c>MarkdownView</c> renders; empty when <see cref="IsPlain"/>.</param>
/// <param name="PlainText">The text as plain text (<see cref="HtmlText.ToPlainText"/> for HTML): what shows when <see cref="IsPlain"/>.</param>
/// <param name="Format">The format it was read in.</param>
/// <param name="IsGuessed">Azure DevOps did not mark the format: it was decided from the text (<see cref="Of"/>).</param>
/// <param name="IsPlain">The HTML could not be translated: shown as plain text with <see cref="PlainNote"/>.</param>
public sealed record WorkItemText(string Markdown, string PlainText, WorkItemTextFormat Format, bool IsGuessed, bool IsPlain)
{
    /// <summary>The note under a text shown as plain text.</summary>
    public const string PlainNote = "Shown as plain text; open it in the browser for images, links and formatting.";

    /// <summary>An empty text.</summary>
    public static WorkItemText Empty { get; } = new(string.Empty, string.Empty, WorkItemTextFormat.Markdown, false, false);

    /// <summary>Whether there is nothing to show (an HTML text of empty tags counts as empty).</summary>
    public bool IsEmpty => IsPlain ? PlainText.Trim().Length == 0 : Markdown.Trim().Length == 0;

    /// <summary>
    /// The muted line under a text whose format was decided from the text: <c>Azure DevOps did not say …; read as HTML
    /// (it holds HTML tags).</c>; null when the format was marked.
    /// </summary>
    public string? FormatNote => IsGuessed
        ? Format == WorkItemTextFormat.Html
            ? "Azure DevOps did not say whether this is Markdown or HTML: read as HTML, since it holds HTML tags."
            : "Azure DevOps did not say whether this is Markdown or HTML: read as Markdown, since it holds no HTML tag."
        : null;

    /// <summary>
    /// Reads <paramref name="text"/> in the format Azure DevOps marked (<paramref name="marked"/>: <c>markdown</c> or
    /// <c>html</c>, any case). Unmarked (null, empty or another word), the text decides: HTML when it holds a tag of a
    /// common HTML element (<see cref="HtmlMarkdown.LooksLikeHtml"/>), else Markdown; the result then says so
    /// (<see cref="IsGuessed"/>). Either way nothing in it is rendered as HTML or run.
    /// </summary>
    public static WorkItemText Of(string? text, string? marked)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Empty;
        }

        WorkItemTextFormat format;
        var guessed = false;
        if (string.Equals(marked, "markdown", StringComparison.OrdinalIgnoreCase))
        {
            format = WorkItemTextFormat.Markdown;
        }
        else if (string.Equals(marked, "html", StringComparison.OrdinalIgnoreCase))
        {
            format = WorkItemTextFormat.Html;
        }
        else
        {
            guessed = true;
            format = HtmlMarkdown.LooksLikeHtml(text) ? WorkItemTextFormat.Html : WorkItemTextFormat.Markdown;
        }

        if (format == WorkItemTextFormat.Markdown)
        {
            return new WorkItemText(text, text, format, guessed, false);
        }

        var plain = HtmlText.ToPlainText(text);
        return HtmlMarkdown.TryTranslate(text, out var markdown)
            ? new WorkItemText(markdown!, plain, format, guessed, false)
            : new WorkItemText(string.Empty, plain, format, guessed, true);
    }
}

/// <summary>A titled large text field of a work item: Description, Acceptance criteria, Repro steps, System info.</summary>
/// <param name="Field">The field's reference name (<c>System.Description</c>).</param>
/// <param name="Title">Its section title.</param>
/// <param name="Text">Its text.</param>
public sealed record WorkItemTextField(string Field, string Title, WorkItemText Text);

/// <summary>
/// What every Markdown view of the work item pane takes besides its text (one for the pane): the image loader (the token
/// only to the organisation's own host, through <c>DescriptionImages</c>), the link command (an absolute http(s) address,
/// on a click only), and the mentions with their commands.
/// </summary>
public sealed record WorkItemTextRendering(
    IMarkdownImages? Images,
    System.Windows.Input.ICommand OpenLink,
    System.Windows.Input.ICommand OpenLinkInBrowser,
    IMarkdownMentions Mentions,
    System.Windows.Input.ICommand OpenMention,
    System.Windows.Input.ICommand OpenMentionInBrowser);
