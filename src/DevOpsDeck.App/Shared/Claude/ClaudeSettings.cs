namespace DevOpsDeck.App.Shared.Claude;

/// <summary>Where a prompt is opened.</summary>
public enum ClaudeRoute
{
    /// <summary>Claude, the desktop app: <c>claude://code/new</c>.</summary>
    Desktop,

    /// <summary>Claude Code in a terminal: <c>claude-cli://open</c>.</summary>
    Terminal,

    /// <summary>The Claude Code extension for VS Code: <c>vscode://anthropic.claude-code/open</c>. Only when chosen.</summary>
    VsCode,
}

/// <summary>What a prompt is about; each has its own template.</summary>
public enum ClaudeKind
{
    PullRequest,
    Comment,
    FailedJob,
    Story,
    Selection,
}

/// <summary>
/// "Send to Claude" (<c>claude</c> in <c>settings.json</c>): where it opens and the prompt texts the user has changed.
/// Personal, never part of a team profile. A null template is the app's own.
/// </summary>
public sealed record ClaudeSettings(
    ClaudeRoute Route = ClaudeRoute.Desktop,
    string? PullRequest = null,
    string? Comment = null,
    string? FailedJob = null,
    string? Story = null,
    string? Selection = null)
{
    public static ClaudeSettings Default { get; } = new();

    /// <summary>The user's text for <paramref name="kind"/>, or null.</summary>
    public string? Changed(ClaudeKind kind) => kind switch
    {
        ClaudeKind.PullRequest => PullRequest,
        ClaudeKind.Comment => Comment,
        ClaudeKind.FailedJob => FailedJob,
        ClaudeKind.Story => Story,
        ClaudeKind.Selection => Selection,
    };

    public string Template(ClaudeKind kind) => Changed(kind) ?? ClaudeTemplates.Default(kind);

    /// <summary>These settings with <paramref name="template"/> for <paramref name="kind"/>; the default text, an empty one or null resets it.</summary>
    public ClaudeSettings With(ClaudeKind kind, string? template)
    {
        var kept = string.IsNullOrWhiteSpace(template)
            || string.Equals(ClaudeText.Lines(template), ClaudeTemplates.Default(kind), StringComparison.Ordinal)
                ? null
                : ClaudeText.Lines(template);
        return kind switch
        {
            ClaudeKind.PullRequest => this with { PullRequest = kept },
            ClaudeKind.Comment => this with { Comment = kept },
            ClaudeKind.FailedJob => this with { FailedJob = kept },
            ClaudeKind.Story => this with { Story = kept },
            ClaudeKind.Selection => this with { Selection = kept },
        };
    }
}
