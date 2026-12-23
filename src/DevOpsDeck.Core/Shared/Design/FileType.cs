namespace DevOpsDeck.App.Shared.Design;

/// <summary>The kinds of file the app tells apart by their icon (<see cref="FileType"/>).</summary>
public enum FileKind
{
    CSharp,
    TypeScript,
    Markup,
    Style,
    Config,
    Project,
    Sql,
    Script,
    Text,
    Image,
    Code,
    Other,
}

/// <summary>
/// What kind of file a name is, for its icon (<c>FileIcon</c>): the one mapping, used wherever a file's icon shows. Each
/// kind has a shape of its own; its colour is <see cref="Token"/>.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">The kind in words (the icon's tooltip and accessible name).</param>
/// <param name="Icon">The icon's resource key in <c>Icons.axaml</c>.</param>
/// <param name="Token">The colour's resource key in <c>Tokens.axaml</c>.</param>
public sealed record FileType(FileKind Kind, string Name, string Icon, string Token)
{
    /// <summary>Every kind, in <see cref="FileKind"/>'s order. Other program code takes the neutral colour.</summary>
    public static IReadOnlyList<FileType> All { get; } =
    [
        new(FileKind.CSharp, "C#, F# or Visual Basic file", "Icon.FileCSharp", "FileKind.CSharp"),
        new(FileKind.TypeScript, "TypeScript or JavaScript file", "Icon.FileTypeScript", "FileKind.TypeScript"),
        new(FileKind.Markup, "XAML, HTML or Razor file", "Icon.FileMarkup", "FileKind.Markup"),
        new(FileKind.Style, "Style sheet", "Icon.FileStyle", "FileKind.Style"),
        new(FileKind.Config, "Configuration or data file", "Icon.FileConfig", "FileKind.Config"),
        new(FileKind.Project, "Project or solution file", "Icon.FileProject", "FileKind.Project"),
        new(FileKind.Sql, "SQL file", "Icon.FileSql", "FileKind.Sql"),
        new(FileKind.Script, "Script or infrastructure file", "Icon.FileScript", "FileKind.Script"),
        new(FileKind.Text, "Markdown or text file", "Icon.FileMarkdown", "FileKind.Text"),
        new(FileKind.Image, "Image file", "Icon.FileImage", "FileKind.Image"),
        new(FileKind.Code, "Code file", "Icon.FileCode", "FileKind.Other"),
        new(FileKind.Other, "File", "Icon.File", "FileKind.Other"),
    ];

    /// <summary>The type of a kind.</summary>
    public static FileType For(FileKind kind) => All[(int)kind];

    /// <summary>The kind of <paramref name="fileName"/>, by its whole name or its extension, ignoring case.</summary>
    public static FileType Of(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return For(KindOf(fileName));
    }

    private static FileKind KindOf(string fileName)
    {
        // Whole names first: these would be read as configuration by their extension.
        switch (fileName.ToLowerInvariant())
        {
            case "dockerfile":
                return FileKind.Script;
            case "package.json" or "global.json" or "nuget.config":
                return FileKind.Project;
        }

        // A dot file (.gitignore) is all extension.
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".cs" or ".fs" or ".vb" => FileKind.CSharp,
            ".ts" or ".tsx" or ".js" or ".jsx" or ".vue" => FileKind.TypeScript,
            ".axaml" or ".xaml" or ".html" or ".cshtml" or ".razor" => FileKind.Markup,
            ".css" or ".scss" or ".less" => FileKind.Style,
            ".json" or ".yaml" or ".yml" or ".xml" or ".config" or ".toml" or ".ini" or ".editorconfig" or ".gitignore" or ".resx" => FileKind.Config,
            ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".sln" or ".slnx" => FileKind.Project,
            ".sql" => FileKind.Sql,
            ".ps1" or ".sh" or ".cmd" or ".bat" or ".tf" or ".bicep" => FileKind.Script,
            ".md" or ".txt" or ".rst" or ".adoc" => FileKind.Text,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".svg" or ".webp" or ".ico" or ".avif" or ".bmp" => FileKind.Image,
            ".py" or ".java" or ".go" or ".rs" or ".c" or ".cpp" or ".h" or ".kt" or ".swift" or ".rb" or ".php" or ".proto" => FileKind.Code,
            _ => FileKind.Other,
        };
    }
}
