using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

/// <summary>Invented clones written as files in a temp folder: no git is run and no real clone is read.</summary>
internal sealed class TestClones : IDisposable
{
    public const string Remote = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api";

    private readonly TempFolder _folder = new();

    public string Root => _folder.Path;

    public string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    public string Write(string relative, string content)
    {
        var path = Path(relative.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>A clone with a <c>.git</c> folder.</summary>
    public string Clone(string name, string branch = "main", string remote = Remote)
    {
        Write($"{name}/.git/config", $"[core]\n\trepositoryformatversion = 0\n[remote \"origin\"]\n\turl = {remote}\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n");
        Write($"{name}/.git/HEAD", $"ref: refs/heads/{branch}\n");
        return Path(name.Split('/'));
    }

    /// <summary>A linked worktree of <paramref name="clone"/>, as <c>git worktree add</c> lays it out.</summary>
    public string Worktree(string clone, string name, string branch, bool relative = false)
    {
        var folder = Path(name);
        var gitDir = Path(clone, ".git", "worktrees", name);
        Write($"{name}/.git", $"gitdir: {(relative ? $"../{clone}/.git/worktrees/{name}" : gitDir)}\n");
        Write($"{clone}/.git/worktrees/{name}/gitdir", System.IO.Path.Combine(folder, ".git") + "\n");
        Write($"{clone}/.git/worktrees/{name}/HEAD", $"ref: refs/heads/{branch}\n");
        Write($"{clone}/.git/worktrees/{name}/commondir", "../..\n");
        return folder;
    }

    public static RepositoryRef Orders { get; } = new(
        "https://dev.azure.com/fabrikam-sample/", "fabrikam-sample", "Sample Project",
        new Guid("5a3c1e00-0000-4000-8000-000000000501"), "orders-api");

    public void Dispose() => _folder.Dispose();
}
