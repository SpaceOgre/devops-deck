using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// <c>checkouts.json</c> in a fixture folder (optional): invented clones, their worktrees and files, the links and search
/// folders the app starts with. Fixture mode reads local checkouts from these alone, never from the disk.
/// </summary>
/// <param name="SearchFolders">The folders "Search your folders" looks under.</param>
/// <param name="Links">The linked repositories.</param>
/// <param name="Clones">The invented clones.</param>
public sealed record FixtureCheckouts(
    IReadOnlyList<string>? SearchFolders = null,
    IReadOnlyList<FixtureLink>? Links = null,
    IReadOnlyList<FixtureClone>? Clones = null)
{
    public const string FileName = "checkouts.json";

    /// <summary>What <c>{root}</c> stands for in every folder.</summary>
    public static string Root => OperatingSystem.IsWindows() ? "D:" : "/Users/alex";

    /// <summary>The fixture folder's file, or an empty set without one.</summary>
    public static FixtureCheckouts Read(string fixtureFolder)
    {
        var path = Path.Combine(fixtureFolder, FileName);
        return File.Exists(path)
            ? JsonSerializer.Deserialize(File.ReadAllText(path), FixtureCheckoutsJsonContext.Default.FixtureCheckouts) ?? new()
            : new();
    }

    public static string Folder(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Path.GetFullPath(folder.Replace("{root}", Root, StringComparison.Ordinal));
    }

    /// <summary>The settings the app starts with.</summary>
    public LocalCheckoutSettings Settings(string organisation) => new(
        [.. (Links ?? []).Select(l => new RepositoryLink(organisation, l.Repository, [.. l.Folders.Select(Folder)]))],
        [.. (SearchFolders ?? []).Select(Folder)]);

    /// <summary>The invented file system: each clone's <c>.git</c>, its worktrees and their files.</summary>
    public MemoryCheckoutFiles Files(string fixtureFolder)
    {
        var files = new MemoryCheckoutFiles();
        AddTo(files, fixtureFolder);
        return files;
    }

    /// <summary>Adds the clones to <paramref name="files"/>.</summary>
    public void AddTo(MemoryCheckoutFiles files, string fixtureFolder)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var clone in Clones ?? [])
        {
            var main = Folder(clone.Folder);
            var common = Path.Combine(main, ".git");
            files.AddFile(Path.Combine(common, "config"), $"[remote \"origin\"]\n\turl = {clone.Remote}\n");
            files.AddFile(Path.Combine(common, "HEAD"), $"ref: refs/heads/{clone.Branch}\n");
            AddFiles(files, fixtureFolder, main, clone.Files);
            foreach (var worktree in clone.Worktrees ?? [])
            {
                var folder = Folder(worktree.Folder);
                var gitDir = Path.Combine(common, "worktrees", Path.GetFileName(folder));
                files.AddFile(Path.Combine(folder, ".git"), $"gitdir: {gitDir}\n");
                files.AddFile(Path.Combine(gitDir, "gitdir"), Path.Combine(folder, ".git") + "\n");
                files.AddFile(Path.Combine(gitDir, "HEAD"), $"ref: refs/heads/{worktree.Branch}\n");
                files.AddFile(Path.Combine(gitDir, "commondir"), "../..\n");
                AddFiles(files, fixtureFolder, folder, worktree.Files);
            }
        }
    }

    private static void AddFiles(MemoryCheckoutFiles files, string fixtureFolder, string folder, IReadOnlyList<FixtureLocalFile>? entries)
    {
        foreach (var entry in entries ?? [])
        {
            files.AddFile(Path.Combine(folder, entry.Path), File.ReadAllBytes(Path.Combine(fixtureFolder, entry.From)));
        }
    }
}

public sealed record FixtureLink(Guid Repository, IReadOnlyList<string> Folders);

public sealed record FixtureClone(
    string Folder, string Remote, string Branch,
    IReadOnlyList<FixtureLocalFile>? Files = null, IReadOnlyList<FixtureWorktree>? Worktrees = null);

public sealed record FixtureWorktree(string Folder, string Branch, IReadOnlyList<FixtureLocalFile>? Files = null);

/// <summary>A file of an invented folder: its path there and the fixture file that holds its bytes.</summary>
public sealed record FixtureLocalFile(string Path, string From);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(FixtureCheckouts))]
internal sealed partial class FixtureCheckoutsJsonContext : JsonSerializerContext;
