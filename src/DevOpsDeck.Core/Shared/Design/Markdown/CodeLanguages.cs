namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// The code languages that get syntax colours, by the name a fenced code block gives (<c>```cs</c>), and the TextMate
/// grammar each one uses. Only these: a block with no language or another one stays in one colour, and nothing guesses
/// a language from the code.
/// </summary>
public static class CodeLanguages
{
    // Fence name (any case) to the language id of TextMateSharp.Grammars.
    private static readonly Dictionary<string, string> _ids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = "csharp",
        ["cs"] = "csharp",
        ["c#"] = "csharp",
        ["typescript"] = "typescript",
        ["ts"] = "typescript",
        ["tsx"] = "typescriptreact",
        ["javascript"] = "javascript",
        ["js"] = "javascript",
        ["jsx"] = "javascriptreact",
        ["json"] = "json",
        ["yaml"] = "yaml",
        ["yml"] = "yaml",
        ["xml"] = "xml",
        ["html"] = "html",
        ["sql"] = "sql",
        ["bash"] = "shellscript",
        ["sh"] = "shellscript",
        ["shell"] = "shellscript",
        ["powershell"] = "powershell",
        ["ps1"] = "powershell",
        ["pwsh"] = "powershell",
        ["diff"] = "diff",
        ["patch"] = "diff",
        ["dockerfile"] = "dockerfile",
        ["docker"] = "dockerfile",
    };

    /// <summary>Every fence name that gets colours.</summary>
    public static IEnumerable<string> Names => _ids.Keys;

    /// <summary>
    /// The grammar's language id for a fence name (<c>cs</c> gives <c>csharp</c>), or null when the block stays in one
    /// colour: no name, or one not listed.
    /// </summary>
    public static string? IdOf(string? fenceName)
    {
        var name = fenceName?.Trim();
        return string.IsNullOrEmpty(name) ? null : _ids.GetValueOrDefault(name);
    }

    // File extensions (any case) the diff viewer colours, beyond the fence names that are extensions already.
    private static readonly Dictionary<string, string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mjs"] = "javascript",
        ["cjs"] = "javascript",
        ["mts"] = "typescript",
        ["cts"] = "typescript",
        ["csproj"] = "xml",
        ["props"] = "xml",
        ["targets"] = "xml",
        ["axaml"] = "xml",
        ["xaml"] = "xml",
        ["config"] = "xml",
        ["resx"] = "xml",
        ["slnx"] = "xml",
        ["htm"] = "html",
        ["psm1"] = "powershell",
        ["psd1"] = "powershell",
    };

    /// <summary>
    /// The grammar's language id for a file, by its extension (<c>src/Export/RetryBudget.cs</c> gives <c>csharp</c>), or
    /// null: the same languages as fenced code, and a few extensions that are one of them (<c>.csproj</c> is XML). A
    /// Dockerfile goes by its name (<c>Dockerfile</c>, <c>Containerfile</c>, <c>Dockerfile.prod</c>), unless its
    /// extension is one the app knows: <c>Dockerfile.md</c> is a text.
    /// </summary>
    public static string? IdOfPath(string? path)
    {
        var name = Path.GetFileName(path ?? string.Empty);
        var extension = Path.GetExtension(name).TrimStart('.');
        var byExtension = extension.Length == 0 ? null
            : _extensions.GetValueOrDefault(extension) ?? (extension is "patch" or "c#" or "docker" ? null : IdOf(extension));
        return byExtension ?? (IsDockerfile(name) ? "dockerfile" : null);
    }

    private static bool IsDockerfile(string name) =>
        name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Containerfile", StringComparison.OrdinalIgnoreCase)
        || name.Length > "Dockerfile.".Length && name.StartsWith("Dockerfile.", StringComparison.OrdinalIgnoreCase)
            && FileType.Of(name).Kind == FileKind.Other
            // Beside a Dockerfile: what it leaves out, and a change to it.
            && !name.EndsWith(".dockerignore", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".patch", StringComparison.OrdinalIgnoreCase);
}
