using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Claude;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>What to open: a file (with a line when known) inside a linked folder, or the folder itself.</summary>
public sealed record EditorTarget(string Path, string Folder, int? Line = null, int Column = 1)
{
    public bool IsFolder => string.Equals(Path, Folder, StringComparison.Ordinal);
}

/// <summary>Whether the editor was started, and why not.</summary>
public sealed record EditorResult(bool Started, string? Problem = null)
{
    public static EditorResult Ok { get; } = new(true);
}

/// <summary>Opens a local file in the user's editor. Fixture mode and tests start nothing.</summary>
public interface IEditorLauncher
{
    /// <summary>Whether VS Code's <c>vscode:</c> links have a handler on this computer.</summary>
    bool IsVsCodeFound { get; }

    Task<EditorResult> OpenAsync(EditorChoice choice, EditorTarget target);

    /// <summary>Whether the route's scheme has a handler on this computer.</summary>
    bool HasClaude(ClaudeRoute route);

    /// <summary>Hands a <see cref="ClaudeLink"/> of the route to the operating system; false when it is not one or did not open.</summary>
    Task<bool> OpenClaudeAsync(ClaudeRoute route, string link);
}

/// <summary>
/// The only <c>vscode:</c> address the app hands to the operating system: <c>vscode://file/{path}[:line:column]</c> of a
/// path <see cref="RepoPath"/> resolved, or of a linked folder, each segment percent-escaped. It does not go through the
/// web launcher and loosens none of its checks.
/// </summary>
public static class VsCodeLink
{
    private const string Prefix = "vscode://file/";

    /// <summary>
    /// The link to a target. A file always gets a position: without one VS Code opens a <c>.code-workspace</c> as a
    /// workspace, with its settings and tasks, not as text.
    /// </summary>
    public static string For(EditorTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.IsFolder ? Build(target.Path) : Build(target.Path, target.Line ?? 1, target.Column);
    }

    public static string Build(string path, int? line = null, int column = 1)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var forward = path.Replace('\\', '/');
        var segments = forward.Split('/');
        var escaped = new StringBuilder();
        for (var i = 0; i < segments.Length; i++)
        {
            if (i > 0)
            {
                escaped.Append('/');
            }

            // The drive ("D:") stays as it is.
            escaped.Append(i == 0 && segments[i] is [_, ':'] ? segments[i] : Uri.EscapeDataString(segments[i]));
        }

        // A rooted Unix path starts with the separator the prefix already has.
        var link = Prefix + (escaped.Length > 0 && escaped[0] == '/' && !forward.StartsWith("//", StringComparison.Ordinal)
            ? escaped.ToString(1, escaped.Length - 1)
            : escaped.ToString());
        return line is { } at
            ? string.Create(CultureInfo.InvariantCulture, $"{link}:{Math.Max(1, at)}:{Math.Max(1, column)}")
            : link;
    }

    /// <summary>
    /// Whether <paramref name="link"/> is such an address, and unchanged by being read as one: scheme <c>vscode</c>, host
    /// <c>file</c>, no user, port, query or fragment.
    /// </summary>
    public static bool IsOurs(string link) =>
        link is not null && link.StartsWith(Prefix, StringComparison.Ordinal)
        && Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && uri.Scheme == "vscode" && uri.Host == "file" && uri.UserInfo.Length == 0 && uri.IsDefaultPort
        && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && string.Equals(uri.AbsoluteUri, link, StringComparison.Ordinal);
}

/// <summary>Another program: an executable the user picked, one argument per item, started without a shell.</summary>
public static partial class EditorProgram
{
    private static readonly string[] _scripts =
    [
        ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msc", ".msi", ".lnk", ".url",
        ".scr", ".pif", ".sh", ".command", ".py", ".rb", ".pl", ".jar", ".scpt",
    ];

    // _shells and script hosts run what they are given: never the program that receives a file.
    private static readonly string[] _shells =
        [
            "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "sh", "bash", "zsh", "wsl", "osascript", "open",
            "explorer", "python", "python3", "pythonw", "py", "node", "msiexec", "regsvr32", "wt", "conhost",
        ];

    /// <summary>Why the program cannot be used, or null. Reads the disk for its existence.</summary>
    public static string? Problem(string? program, ICheckoutFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (string.IsNullOrWhiteSpace(program))
        {
            return "Choose the program.";
        }

        if (!System.IO.Path.IsPathFullyQualified(program))
        {
            return "The program needs its full path.";
        }

        // Windows drops trailing dots and spaces, so "x.cmd." would run x.cmd.
        var name = System.IO.Path.GetFileName(program).TrimEnd('.', ' ');
        var extension = System.IO.Path.GetExtension(name);
        if (_scripts.Contains(extension, StringComparer.OrdinalIgnoreCase)
            || (OperatingSystem.IsWindows() && !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            return "Choose a program (.exe), not a script.";
        }

        if (_shells.Contains(System.IO.Path.GetFileNameWithoutExtension(name), StringComparer.OrdinalIgnoreCase))
        {
            return "A shell or script host cannot be the editor.";
        }

        return files.FileExists(program) ? null : "The program was not found.";
    }

    /// <summary>
    /// The arguments: each item is one argument, its placeholders replaced in one pass (a file name holding
    /// <c>{line}</c> stays as it is). For a folder, the folder alone.
    /// </summary>
    public static IReadOnlyList<string> Arguments(IReadOnlyList<string>? template, EditorTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.IsFolder)
        {
            return [target.Folder];
        }

        return [.. (template is { Count: > 0 } ? template : ["{file}"]).Select(item => Placeholder().Replace(item, match => match.Groups[1].Value switch
        {
            "file" => target.Path,
            "line" => (target.Line ?? 1).ToString(CultureInfo.InvariantCulture),
            "column" => target.Column.ToString(CultureInfo.InvariantCulture),
            _ => target.Folder,
        }))];
    }

    [GeneratedRegex(@"\{(file|line|column|folder)\}")]
    private static partial Regex Placeholder();
}

/// <summary>The real launcher: a VS Code link handed to the OS, or the user's program started without a shell.</summary>
public sealed class EditorLauncher : IEditorLauncher
{
    private readonly ICheckoutFiles _files;
    private readonly Func<Uri, Task<bool>> _openUri;
    private readonly Func<ProcessStartInfo, bool> _start;
    private readonly Lazy<bool> _vsCode;
    private readonly Func<string, bool> _handles;

    /// <param name="openUri">Hands a checked <c>vscode:</c> or Claude address to the OS.</param>
    /// <param name="handles">Whether a scheme has a handler (the Claude routes).</param>
    /// <param name="vsCodeFound">Whether the <c>vscode</c> scheme has a handler, asked once.</param>
    /// <param name="start">Starts a program (tests record instead).</param>
    public EditorLauncher(
        ICheckoutFiles files,
        Func<Uri, Task<bool>> openUri,
        Func<bool> vsCodeFound,
        Func<ProcessStartInfo, bool>? start = null,
        Func<string, bool>? handles = null)
    {
        _handles = handles ?? VsCodeScheme.Handles;
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _openUri = openUri ?? throw new ArgumentNullException(nameof(openUri));
        _vsCode = new Lazy<bool>(vsCodeFound ?? throw new ArgumentNullException(nameof(vsCodeFound)));
        _start = start ?? (info =>
        {
            using var process = Process.Start(info);
            return process is not null;
        });
    }

    public bool IsVsCodeFound => _vsCode.Value;

    public bool HasClaude(ClaudeRoute route) => route == ClaudeRoute.VsCode ? IsVsCodeFound : _handles(ClaudeLink.Scheme(route));

    public async Task<bool> OpenClaudeAsync(ClaudeRoute route, string link) =>
        ClaudeLink.IsOurs(route, link) && await _openUri(ClaudeLink.ToUri(link));

    public async Task<EditorResult> OpenAsync(EditorChoice choice, EditorTarget target)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(target);
        if (choice.Kind == EditorKind.VsCode)
        {
            if (!IsVsCodeFound)
            {
                return new EditorResult(false, "VS Code was not found. Choose another program in Settings › Folders and editor.");
            }

            var link = VsCodeLink.For(target);
            return !VsCodeLink.IsOurs(link) ? new EditorResult(false, "This path cannot be opened in VS Code.")
                : await _openUri(new Uri(link)) ? EditorResult.Ok
                : new EditorResult(false, "VS Code did not open.");
        }

        // Which programs are built on VS Code cannot be told, and they would open a workspace with its settings and tasks.
        if (!target.IsFolder && target.Path.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase))
        {
            return new EditorResult(false, "A .code-workspace file is not opened with another program: VS Code and editors built on it would open it as a workspace, with its settings and tasks.");
        }

        return await Task.Run(() =>
        {
            if (EditorProgram.Problem(choice.Program, _files) is { } problem)
            {
                return new EditorResult(false, $"{problem} See Settings › Folders and editor.");
            }

            var info = new ProcessStartInfo { FileName = choice.Program!, UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(choice.Program)! };
            foreach (var argument in EditorProgram.Arguments(choice.Arguments, target))
            {
                info.ArgumentList.Add(argument);
            }

            try
            {
                return _start(info) ? EditorResult.Ok : new EditorResult(false, "The program did not start.");
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                return new EditorResult(false, $"The program did not start ({ex.GetType().Name}).");
            }
        });
    }
}

/// <summary>Fixture mode's and tests' launcher: starts nothing and writes what it would have to stderr.</summary>
public sealed class ConsoleEditorLauncher : IEditorLauncher
{
    private readonly List<string> _opened = [];

    public bool IsVsCodeFound => true;

    /// <summary>Tests: how an open ends instead (slow, or throwing).</summary>
    internal Func<Task<EditorResult>>? Answer { get; set; }

    /// <summary>What it would have opened or started, oldest first.</summary>
    public IReadOnlyList<string> Opened => _opened;

    /// <summary>Tests: the routes this computer does not have. Fixture mode has all of them.</summary>
    internal HashSet<ClaudeRoute> Missing { get; } = [];

    /// <summary>Tests: how opening Claude ends instead.</summary>
    internal Func<Task<bool>>? ClaudeAnswer { get; set; }

    public bool HasClaude(ClaudeRoute route) => !Missing.Contains(route);

    public Task<bool> OpenClaudeAsync(ClaudeRoute route, string link)
    {
        if (!ClaudeLink.IsOurs(route, link))
        {
            return Task.FromResult(false);
        }

        _opened.Add($"would open {link}");
        Console.Error.WriteLine($"Fixture mode: would open {link}");
        return ClaudeAnswer?.Invoke() ?? Task.FromResult(true);
    }

    public Task<EditorResult> OpenAsync(EditorChoice choice, EditorTarget target)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(target);
        var line = choice.Kind == EditorKind.VsCode
            ? $"would open {VsCodeLink.For(target)}"
            : $"would start {choice.Program} {string.Join(' ', EditorProgram.Arguments(choice.Arguments, target).Select(a => $"[{a}]"))}";
        _opened.Add(line);
        Console.Error.WriteLine($"Fixture mode: {line}");
        return Answer?.Invoke() ?? Task.FromResult(EditorResult.Ok);
    }
}
