using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

public class GitFolderTests
{
    private static readonly DiskCheckoutFiles _disk = new();

    private const string Commit = "0123456789012345678901234567890123456789";

    [Test]
    public async Task A_clone_with_a_git_folder_gives_its_branch_and_remote()
    {
        using var clones = new TestClones();
        var folder = clones.Clone("orders-api", "feature/x");

        var read = GitFolder.Read(_disk, folder);

        await Assert.That(read.State).IsEqualTo(GitFolderState.Ok);
        await Assert.That(read.Folder!.Branch).IsEqualTo("feature/x");
        await Assert.That(read.Folder.IsDetached).IsFalse();
        await Assert.That(read.Folder!.Remotes.Single()).IsEqualTo(TestClones.Remote);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_worktree_reads_through_its_git_file_and_commondir(bool relative)
    {
        using var clones = new TestClones();
        clones.Clone("orders-api");
        var worktree = clones.Worktree("orders-api", "retry", "feature/retry", relative);

        var read = GitFolder.Read(_disk, worktree);

        await Assert.That(read.State).IsEqualTo(GitFolderState.Ok);
        await Assert.That(read.Folder!.Branch).IsEqualTo("feature/retry");
        await Assert.That(read.Folder!.Remotes.Single()).IsEqualTo(TestClones.Remote);
    }

    [Test]
    public async Task Worktrees_list_the_main_folder_and_skip_those_that_are_gone()
    {
        using var clones = new TestClones();
        var main = clones.Clone("orders-api");
        var retry = clones.Worktree("orders-api", "retry", "feature/retry");
        clones.Worktree("orders-api", "gone", "feature/gone");
        Directory.Delete(clones.Path("gone"), recursive: true);

        var fromMain = GitFolder.Read(_disk, main).Folder!.Worktrees(_disk);
        var fromWorktree = GitFolder.Read(_disk, retry).Folder!.Worktrees(_disk);

        await Assert.That(string.Join('|', fromMain.Select(w => w.Branch).Order())).IsEqualTo("feature/retry|main");
        await Assert.That(string.Join('|', fromWorktree.Select(w => w.Branch).Order())).IsEqualTo("feature/retry|main");
    }

    [Test]
    public async Task Missing_not_git_and_unreadable_are_states_never_exceptions()
    {
        using var clones = new TestClones();
        clones.Write("plain/readme.txt", "x");
        clones.Write("broken/.git", "not a pointer");
        clones.Write("dangling/.git", "gitdir: ../nowhere\n");
        clones.Write("empty/.git/description", "x");

        await Assert.That(GitFolder.Read(_disk, clones.Path("no-such")).State).IsEqualTo(GitFolderState.Missing);
        await Assert.That(GitFolder.Read(_disk, "relative/folder").State).IsEqualTo(GitFolderState.Missing);
        await Assert.That(GitFolder.Read(_disk, clones.Path("plain")).State).IsEqualTo(GitFolderState.NotGit);
        await Assert.That(GitFolder.Read(_disk, clones.Path("broken")).State).IsEqualTo(GitFolderState.Unreadable);
        await Assert.That(GitFolder.Read(_disk, clones.Path("dangling")).State).IsEqualTo(GitFolderState.Unreadable);
        await Assert.That(GitFolder.Read(_disk, clones.Path("empty")).State).IsEqualTo(GitFolderState.Unreadable);
    }

    [Test]
    public async Task A_detached_head_has_no_branch_and_a_reftable_placeholder_is_unknown()
    {
        using var clones = new TestClones();
        var detached = clones.Clone("detached");
        clones.Write("detached/.git/HEAD", Commit + "\n");
        var reftable = clones.Clone("reftable", ".invalid");

        var first = GitFolder.Read(_disk, detached).Folder!;
        var second = GitFolder.Read(_disk, reftable).Folder!;

        await Assert.That(first.IsDetached).IsTrue();
        await Assert.That(first.Branch).IsNull();
        await Assert.That(first.Commit(_disk)).IsEqualTo(Commit);
        await Assert.That(second.Branch).IsNull();
        await Assert.That(second.IsDetached).IsFalse();
    }

    [Test]
    public async Task The_commit_comes_from_a_loose_ref_or_packed_refs()
    {
        using var clones = new TestClones();
        var loose = clones.Clone("loose");
        clones.Write("loose/.git/refs/heads/main", Commit + "\n");
        var packed = clones.Clone("packed");
        clones.Write("packed/.git/packed-refs", $"# pack-refs with: peeled fully-peeled sorted \r\n{Commit} refs/heads/main\r\n");

        await Assert.That(GitFolder.Read(_disk, loose).Folder!.Commit(_disk)).IsEqualTo(Commit);
        await Assert.That(GitFolder.Read(_disk, packed).Folder!.Commit(_disk)).IsEqualTo(Commit);
        await Assert.That(GitFolder.Read(_disk, clones.Clone("none")).Folder!.Commit(_disk)).IsNull();
    }

    [Test]
    public async Task Origin_comes_first_and_comments_and_quotes_are_read()
    {
        using var clones = new TestClones();
        var folder = clones.Clone("orders-api");
        clones.Write("orders-api/.git/config", "[remote \"upstream\"]\n url = https://example.test/a.git # mine\n[remote \"origin\"]\n url = \"https://example.test/b.git\"\n[branch \"main\"]\n url = no\n");

        var remotes = GitFolder.Read(_disk, folder).Folder!.Remotes;

        await Assert.That(string.Join('|', remotes)).IsEqualTo("https://example.test/b.git|https://example.test/a.git");
    }

    [Test]
    public async Task Find_clones_stops_at_a_clone_and_at_three_levels_and_skips_build_and_hidden_folders()
    {
        using var clones = new TestClones();
        clones.Clone("a");
        clones.Clone("a/inner");
        clones.Clone("group/team/b");
        clones.Clone("group/team/deeper/c");
        clones.Clone("node_modules/d");
        clones.Clone("bin/e");
        clones.Clone("obj/f");
        clones.Clone(".hidden/g");
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(clones.Path(".hidden"), FileAttributes.Directory | FileAttributes.Hidden);
        }

        var found = CloneFinder.Find(_disk, [clones.Root], CancellationToken.None);

        var names = found.Clones.Select(c => Path.GetRelativePath(clones.Root, c.Folder.Root).Replace('\\', '/')).Order().ToList();
        await Assert.That(string.Join('|', names)).IsEqualTo("a|group/team/b");
        await Assert.That(found.HitLimit).IsFalse();
    }

    [Test]
    public async Task Find_clones_can_be_cancelled()
    {
        // The folder limit is HostileRepositoryTests.The_folder_limit_counts_what_is_queued.
        var files = new MemoryCheckoutFiles();
        var root = Path.Combine(Path.GetTempPath(), "many");
        files.AddDirectory(Path.Combine(root, "f0"));
        files.AddDirectory(Path.Combine(root, "f1"));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.That(() => CloneFinder.Find(files, [root], cancelled.Token)).Throws<OperationCanceledException>();
    }
}
