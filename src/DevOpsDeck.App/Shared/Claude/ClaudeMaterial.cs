using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// What one "Send to Claude" is about: only what the pane already holds. Every string is untrusted and raw; the builder
/// cleans it (<see cref="ClaudeText"/>).
/// </summary>
/// <param name="Kind">Which template.</param>
/// <param name="Subject">For the dialog's title: "a comment on !4821".</param>
/// <param name="Name">For the overflow file's name: <c>pullrequest-4821</c>.</param>
/// <param name="Values">The inline placeholders' values by name (no braces).</param>
/// <param name="Blocks">The quoted material by placeholder name.</param>
public sealed record ClaudeMaterial(
    ClaudeKind Kind,
    string Subject,
    string Name,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, ClaudeBlock> Blocks)
{
    /// <summary>The repositories whose linked folder may be used, the best first; the first one found is used.</summary>
    public IReadOnlyList<ClaudeFolderCandidate> Folders { get; init; } = [];
}

/// <summary>A repository and the branch the work is on, or null (a fork, or none).</summary>
public sealed record ClaudeFolderCandidate(RepositoryRef Repository, string? Branch);

/// <summary>Quoted material: it goes into the prompt inside a fence it cannot close, labelled as data.</summary>
public abstract record ClaudeBlock;

/// <summary>How a text is cut when the prompt is too long.</summary>
public enum ClaudeCut
{
    /// <summary>The start is kept.</summary>
    Plain,

    /// <summary>The first 2,000 characters are kept first of all.</summary>
    Description,

    /// <summary>Whole lines are dropped from the start: the end is what is kept.</summary>
    Log,
}

/// <summary>One quoted text. <paramref name="Source"/> names it: "the description by Ivo Sample".</summary>
public sealed record ClaudeQuote(string Text, string Source, ClaudeCut Cut = ClaudeCut.Plain) : ClaudeBlock
{
    /// <summary>
    /// The app's own words for what the pane left out of the text, or null: "3 more error lines left out". It is in no file
    /// either, so it never reads as what the builder cuts ("not shown here").
    /// </summary>
    public string? LeftOut { get; init; }
}

/// <summary>The app's own words in place of material it does not have: "The comment threads are not loaded."</summary>
public sealed record ClaudeNote(string Text) : ClaudeBlock;

/// <summary>Comment threads, each in its own fence.</summary>
public sealed record ClaudeThreads(IReadOnlyList<ClaudeThread> Threads) : ClaudeBlock;

/// <param name="Where"><c>src/x.cs, line 42</c>, or empty for a thread on the whole pull request.</param>
/// <param name="Comments">Oldest first.</param>
public sealed record ClaudeThread(string Where, IReadOnlyList<ClaudeComment> Comments);

/// <param name="Text">The comment's text, already through <see cref="ClaudeText.Markdown"/>.</param>
public sealed record ClaudeComment(string Author, string Text);
