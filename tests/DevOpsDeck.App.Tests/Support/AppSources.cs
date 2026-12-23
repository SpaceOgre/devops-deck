using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// The projects the app's own code is in, for the tests that check a rule by reading its source or its types: a rule
/// holds in all of them. A new project with app code goes in here.
/// </summary>
internal static class AppSources
{
    private static readonly string[] _projects = ["DevOpsDeck.App", "DevOpsDeck.Core"];

    /// <summary>The compiled projects.</summary>
    public static IReadOnlyList<System.Reflection.Assembly> Assemblies { get; } = [typeof(ActionPipeline).Assembly, System.Reflection.Assembly.Load("DevOpsDeck.Core")];

    /// <summary>The projects' source folders.</summary>
    public static IReadOnlyList<string> Folders() => [.. _projects.Select(p => Path.Combine(Root(), "src", p))];

    /// <summary>The repository's root folder.</summary>
    public static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DevOpsDeck.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (DevOpsDeck.slnx) was not found above the test's folder.");
    }

    /// <summary>
    /// The files under <paramref name="folder"/> (from the root) with one of <paramref name="extensions"/>, without the build's
    /// output, each by its path from the root with forward slashes.
    /// </summary>
    public static IEnumerable<(string Path, string Text)> Files(string folder, params string[] extensions) =>
        Directory.EnumerateFiles(Path.Combine(Root(), folder), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f)))
            .Select(f => (Full: f, Path: Path.GetRelativePath(Root(), f).Replace('\\', '/')))
            .Where(f => !f.Path.Contains("/obj/", StringComparison.Ordinal) && !f.Path.Contains("/bin/", StringComparison.Ordinal))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => (f.Path, File.ReadAllText(f.Full).ReplaceLineEndings("\n")));
}
