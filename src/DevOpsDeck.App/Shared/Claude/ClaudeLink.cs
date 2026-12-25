using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// The only <c>claude:</c>, <c>claude-cli:</c> and Claude <c>vscode:</c> addresses the app hands to the operating system,
/// one exact form per route:
/// <list type="bullet">
/// <item><c>claude://code/new?q={prompt}[&amp;folder={folder}]</c></item>
/// <item><c>claude-cli://open?q={prompt}[&amp;cwd={folder}]</c></item>
/// <item><c>vscode://anthropic.claude-code/open?prompt={prompt}</c></item>
/// </list>
/// Every value is percent-escaped, so a link holds no space, quote or control character. Nothing here goes through the
/// web launcher, and none of its checks is loosened.
/// </summary>
public static partial class ClaudeLink
{
    // The longest prompt of each route, in characters. How long a link each app takes through Windows has not been tried:
    // change the route's number here when it is known. The rest of a longer material goes to the file.
    private const int DesktopBudget = 12_000;
    private const int TerminalBudget = 4_500;
    private const int VsCodeBudget = 4_500;

    /// <summary>
    /// The longest link of any route (escaping makes a prompt longer): under the 32,767 characters of a Windows command
    /// line. Windows may stop much earlier: not tried.
    /// </summary>
    public const int MaxLength = 30_000;

    /// <summary>The longest prompt of a route, in characters.</summary>
    public static int Budget(ClaudeRoute route) => route switch
    {
        ClaudeRoute.Desktop => DesktopBudget,
        ClaudeRoute.Terminal => TerminalBudget,
        ClaudeRoute.VsCode => VsCodeBudget,
    };

    /// <summary>The scheme whose registration says the route exists.</summary>
    public static string Scheme(ClaudeRoute route) => route switch
    {
        ClaudeRoute.Desktop => "claude",
        ClaudeRoute.Terminal => "claude-cli",
        ClaudeRoute.VsCode => "vscode",
    };

    private static string Prefix(ClaudeRoute route) => route switch
    {
        ClaudeRoute.Desktop => "claude://code/new?q=",
        ClaudeRoute.Terminal => "claude-cli://open?q=",
        ClaudeRoute.VsCode => "vscode://anthropic.claude-code/open?prompt=",
    };

    /// <summary>The folder's parameter with its separator, or null for a route that takes none.</summary>
    private static string? FolderParameter(ClaudeRoute route) => route switch
    {
        ClaudeRoute.Desktop => "&folder=",
        ClaudeRoute.Terminal => "&cwd=",
        ClaudeRoute.VsCode => null,
    };

    /// <summary>The link; a folder the route cannot take, or one that is not allowed, is left out.</summary>
    public static string Build(ClaudeRoute route, string prompt, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var link = Prefix(route) + Uri.EscapeDataString(prompt);
        return FolderParameter(route) is { } name && folder is not null && IsFolderAllowed(folder)
            ? link + name + Uri.EscapeDataString(folder)
            : link;
    }

    /// <summary>
    /// Whether a folder may be named in a link: a full local path, not a network one, without <c>..</c>, control or
    /// invisible characters. The caller has checked it with <c>LocalPaths</c> first.
    /// </summary>
    public static bool IsFolderAllowed(string folder) =>
        folder is { Length: > 0 }
        && Path.IsPathFullyQualified(folder)
        && !folder.StartsWith(@"\\", StringComparison.Ordinal)
        && !folder.StartsWith("//", StringComparison.Ordinal)
        && !folder.Split('/', '\\').Contains("..")
        && string.Equals(ClaudeText.Visible(folder), folder, StringComparison.Ordinal)
        && folder.IndexOfAny(['\n', '\t']) < 0;

    /// <summary>
    /// Whether <paramref name="link"/> is exactly such an address of the route: its prefix, the prompt, at most the
    /// route's folder parameter with an allowed folder, nothing else, and not longer than <see cref="MaxLength"/>.
    /// </summary>
    public static bool IsOurs(ClaudeRoute route, string link)
    {
        if (link is null || link.Length > MaxLength || !Enum.IsDefined(route) || !link.StartsWith(Prefix(route), StringComparison.Ordinal))
        {
            return false;
        }

        var values = link[Prefix(route).Length..];
        if (FolderParameter(route) is { } name && values.IndexOf(name, StringComparison.Ordinal) is var at and >= 0)
        {
            var folder = values[(at + name.Length)..];
            values = values[..at];
            if (!Escaped().IsMatch(folder) || !IsFolderAllowed(Uri.UnescapeDataString(folder)))
            {
                return false;
            }
        }

        return Escaped().IsMatch(values) && string.Equals(ToUri(link).AbsoluteUri, link, StringComparison.Ordinal);
    }

    /// <summary>The link as the <see cref="Uri"/> the operating system gets, unchanged.</summary>
    public static Uri ToUri(string link) =>
        link.StartsWith("claude-cli:", StringComparison.Ordinal)
            // Without this a slash is put before the query: "open/?q=" instead of the documented "open?q=".
            ? new Uri(link, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true })
            : new Uri(link);

    /// <summary>What <see cref="Uri.EscapeDataString(string)"/> writes, and nothing else.</summary>
    [GeneratedRegex(@"\A(?:[A-Za-z0-9\-._~]|%[0-9A-F]{2})*\z")]
    private static partial Regex Escaped();
}
