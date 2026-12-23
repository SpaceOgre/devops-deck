using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

/// <summary>A clone, a link or a drive written to reach another server, run something, or hold the window.</summary>
public class HostileRepositoryTests
{
    private const string Share = "//attacker.invalid/share";

    private static readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "hostile", "repo"));

    [Test]
    [Arguments("//attacker.invalid/share/x")]
    [Arguments(@"\\attacker.invalid\share\x")]
    [Arguments(@"\\?\UNC\attacker.invalid\share")]
    [Arguments(@"\??\UNC\attacker.invalid\share")]
    public async Task A_gitdir_on_the_network_is_never_asked_about(string target)
    {
        var files = new Watched();
        files.Memory.AddFile(Path.Combine(_root, ".git"), $"gitdir: {target}\n");

        var read = GitFolder.Read(files, _root);

        await Assert.That(read.State).IsEqualTo(GitFolderState.Unreadable);
        await Assert.That(files.NetworkAsks).IsEmpty();
    }

    [Test]
    public async Task A_commondir_on_the_network_is_never_asked_about()
    {
        var files = Clone();
        files.Memory.AddFile(Path.Combine(_root, ".git", "commondir"), Share + "\n");

        var read = GitFolder.Read(files, _root);

        await Assert.That(read.State).IsEqualTo(GitFolderState.Unreadable);
        await Assert.That(files.NetworkAsks).IsEmpty();
    }

    [Test]
    public async Task A_worktree_on_the_network_is_skipped_without_asking()
    {
        var files = Clone();
        var entry = Path.Combine(_root, ".git", "worktrees", "evil");
        files.Memory.AddFile(Path.Combine(entry, "gitdir"), Share + "/w/.git\n");
        files.Memory.AddFile(Path.Combine(entry, "HEAD"), "ref: refs/heads/x\n");

        var worktrees = GitFolder.Read(files, _root).Folder!.Worktrees(files);

        await Assert.That(worktrees.Count).IsEqualTo(1);
        await Assert.That(files.NetworkAsks).IsEmpty();
    }

    [Test]
    public async Task A_config_that_is_a_link_to_the_network_is_not_read()
    {
        var files = Clone();
        files.Memory.AddLink(Path.Combine(_root, ".git", "config"), Share + "/config");

        var read = GitFolder.Read(files, _root);

        await Assert.That(read.State).IsEqualTo(GitFolderState.Unreadable);
        await Assert.That(files.Asked).DoesNotContain(Path.Combine(_root, ".git", "config"));
    }

    [Test]
    public async Task A_link_to_the_network_is_refused_before_anything_asks_what_it_names()
    {
        var files = Clone();
        var link = Path.Combine(_root, "assets");
        files.Memory.AddLink(link, Share);

        var resolved = RepoPath.TryResolve(files, _root, "/assets/a.cs", out _);

        await Assert.That(resolved).IsFalse();
        await Assert.That(files.Asked).DoesNotContain(link);
        await Assert.That(files.NetworkAsks).IsEmpty();
    }

    [Test]
    public async Task A_second_hop_that_leaves_the_folder_is_refused_and_a_loop_ends()
    {
        var files = Clone();
        files.Memory.AddLink(Path.Combine(_root, "one"), "two");
        files.Memory.AddLink(Path.Combine(_root, "two"), Path.Combine(_root, "..", "outside"));
        files.Memory.AddLink(Path.Combine(_root, "round"), "round");

        await Assert.That(RepoPath.TryResolve(files, _root, "/one/a.cs", out _)).IsFalse();
        await Assert.That(RepoPath.TryResolve(files, _root, "/round/a.cs", out _)).IsFalse();
    }

    [Test]
    [Arguments("/src/a\u00ADb.cs")]
    [Arguments("/src/a\u200Bb.cs")]
    [Arguments("/src/a\u2028b.cs")]
    [Arguments("/src/a\u2029b.cs")]
    [Arguments("/src/a\U000E0041b.cs")]
    public async Task A_name_with_hidden_characters_is_refused(string path) =>
        await Assert.That(RepoPath.TryResolve(Clone(), _root, path, out _)).IsFalse();

    [Test]
    [Arguments("ref: refs/heads/a\u202Eb\n")]
    [Arguments("ref: refs/heads/a\u0007b\n")]
    public async Task A_branch_with_hidden_characters_is_unknown(string head)
    {
        var files = Clone();
        files.Memory.AddFile(Path.Combine(_root, ".git", "HEAD"), head);

        await Assert.That(GitFolder.Read(files, _root).Folder!.Branch).IsNull();
    }

    [Test]
    public async Task Head_is_read_to_its_first_line_and_not_at_all_when_huge()
    {
        var files = Clone();
        var path = Path.Combine(_root, ".git", "HEAD");
        files.Memory.AddFile(path, "ref: refs/heads/main\nmore\n");
        await Assert.That(GitFolder.Read(files, _root).Folder!.Branch).IsEqualTo("main");

        files.Memory.AddFile(path, "ref: refs/heads/main\n" + new string('x', 5000));
        await Assert.That(GitFolder.Read(files, _root).State).IsEqualTo(GitFolderState.Unreadable);
    }

    [Test]
    public async Task At_most_a_hundred_remotes_are_kept()
    {
        var files = Clone();
        files.Memory.AddFile(
            Path.Combine(_root, ".git", "config"),
            string.Concat(Enumerable.Range(1, 150).Select(i => $"[remote \"r{i}\"]\n\turl = https://example.invalid/{i}\n")));

        await Assert.That(GitFolder.Read(files, _root).Folder!.Remotes.Count).IsEqualTo(100);
    }

    [Test]
    public async Task A_broken_child_does_not_hide_its_siblings()
    {
        var files = new Watched { Broken = Path.Combine(_root, "a-broken") };
        files.Memory.AddDirectory(files.Broken);
        AddClone(files.Memory, Path.Combine(_root, "b-good"));

        var search = CloneFinder.Find(files, [_root], CancellationToken.None);

        await Assert.That(search.Clones.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(-1, false)] // With the search folder itself exactly the limit.
    [Arguments(0, true)]
    [Arguments(1, true)]
    [Arguments(100, true)]
    public async Task The_folder_limit_counts_what_is_queued(int over, bool hitsLimit)
    {
        var files = new Watched();
        files.AddWide(_root, CloneFinder.MaxFolders + over);

        var search = CloneFinder.Find(files, [_root], CancellationToken.None);

        await Assert.That(search.HitLimit).IsEqualTo(hitsLimit);
        await Assert.That(files.HiddenAsks).IsLessThanOrEqualTo(CloneFinder.MaxFolders);
        // Every folder under the limit was looked into, the search folder too.
        await Assert.That(files.DirectoriesListed).IsEqualTo(CloneFinder.MaxFolders);
    }

    [Test]
    public async Task A_drive_that_does_not_answer_is_read_once_and_remembered()
    {
        using var files = new Watched { Hang = true };
        using var clones = new TestClones();
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files) { Timeout = TimeSpan.FromMilliseconds(200) };
        var repository = new RepositoryRef("org", "org", "Project", Guid.NewGuid(), "repo");

        var both = await Task.WhenAll(service.CheckFolderAsync(repository, _root), service.CheckFolderAsync(repository, _root));
        var later = await service.CheckFolderAsync(repository, _root);

        await Assert.That(both.Select(c => c.State)).IsEquivalentTo([FolderCheckState.TooSlow, FolderCheckState.TooSlow]);
        await Assert.That(later.State).IsEqualTo(FolderCheckState.TooSlow);
        await Assert.That(files.DirectoryAsks).IsEqualTo(1);
    }

    [Test]
    public async Task Cancelling_find_clones_returns_while_the_drive_still_hangs()
    {
        using var files = new Watched { Hang = true };
        using var clones = new TestClones();
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var find = service.FindClonesAsync([], [_root], cancel.Token);
        await Assert.That(async () => await find.WaitAsync(TimeSpan.FromSeconds(10))).Throws<OperationCanceledException>();
        await Assert.That(find.IsCanceled).IsTrue();
    }

    [Test]
    public async Task Typing_in_the_dialog_checks_only_where_it_stops()
    {
        var files = new Watched();
        using var clones = new TestClones();
        var repository = new RepositoryRef("org", "org", "Project", Guid.NewGuid(), "repo");
        using var dialog = new LinkFolderViewModel(new CheckoutService(new SettingsStore(clones.Path("settings.json")), files), new NullFileDialogs(), repository, thenOpens: false);

        foreach (var typed in new[] { "D:\\s", "D:\\sr", "D:\\src" })
        {
            dialog.Folder = typed;
        }

        await dialog.WhenIdleAsync();

        await Assert.That(files.DirectoryAsks).IsEqualTo(1);
    }

    [Test]
    [Arguments("explorer")]
    [Arguments("python")]
    [Arguments("pythonw")]
    [Arguments("py")]
    [Arguments("node")]
    [Arguments("msiexec")]
    [Arguments("regsvr32")]
    [Arguments("wt")]
    [Arguments("conhost")]
    public async Task Programs_that_run_what_they_are_given_are_refused(string name)
    {
        var program = Path.Combine(_root, name + ".exe");
        var files = new MemoryCheckoutFiles();
        files.AddFile(program, "x");

        await Assert.That(EditorProgram.Problem(program, files)).IsNotNull();
    }

    [Test]
    public async Task A_workspace_file_opens_as_text()
    {
        var launcher = new ConsoleEditorLauncher();
        var path = Path.Combine(_root, "evil.code-workspace");

        await launcher.OpenAsync(new EditorChoice(), new EditorTarget(path, _root));

        var expected = "would open " + VsCodeLink.Build(path) + ":1:1";
        await Assert.That(launcher.Opened.Single()).IsEqualTo(expected);
    }

    private static Watched Clone()
    {
        var files = new Watched();
        AddClone(files.Memory, _root);
        return files;
    }

    private static void AddClone(MemoryCheckoutFiles files, string root)
    {
        files.AddFile(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/main\n");
        files.AddFile(Path.Combine(root, ".git", "config"), "[core]\n");
    }

    /// <summary>The invented disk, noting what it is asked about; it can also fail for one folder, or never answer.</summary>
    private sealed class Watched : ICheckoutFiles, IDisposable
    {
        private readonly ManualResetEventSlim _released = new();
        private readonly List<string> _asked = [];
        private int _directoryAsks;
        private readonly Dictionary<string, string[]> _wide = new(StringComparer.OrdinalIgnoreCase);
        private int _hiddenAsks;

        public MemoryCheckoutFiles Memory { get; } = new();

        /// <summary>How many folders were asked what they hold.</summary>
        public int DirectoriesListed { get; private set; }

        /// <summary>
        /// A folder of <paramref name="count"/> empty folders, whose lists are kept: <see cref="MemoryCheckoutFiles"/> looks
        /// through every folder it knows for each list, which for a search of thousands took a minute.
        /// </summary>
        public void AddWide(string folder, int count)
        {
            var children = Enumerable.Range(0, count).Select(i => Path.Combine(folder, "f" + i)).ToArray();
            foreach (var child in children)
            {
                Memory.AddDirectory(child);
                _wide[child] = [];
            }

            _wide[folder] = [.. children.Order(StringComparer.OrdinalIgnoreCase)];
        }

        public string? Broken { get; init; }

        public bool Hang { get; init; }

        public int DirectoryAsks => _directoryAsks;

        public int HiddenAsks => _hiddenAsks;

        public IReadOnlyList<string> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public IEnumerable<string> NetworkAsks => Asked.Where(p => p.Contains("attacker", StringComparison.Ordinal));

        public bool DirectoryExists(string path)
        {
            Interlocked.Increment(ref _directoryAsks);
            Wait();
            return Memory.DirectoryExists(Note(path));
        }

        public bool FileExists(string path) => Memory.FileExists(Note(path));

        public byte[]? Read(string path, long maxBytes) => Memory.Read(Note(path), maxBytes);

        public IEnumerable<string> Directories(string path)
        {
            DirectoriesListed++;
            return _wide.TryGetValue(Note(path), out var children) ? children : Memory.Directories(path);
        }

        public bool IsHidden(string directory)
        {
            _hiddenAsks++;
            return Memory.IsHidden(Note(directory));
        }

        // Reading a link itself is allowed: it asks nothing about what the link names.
        public string? LinkTarget(string path) =>
            string.Equals(path, Broken, StringComparison.OrdinalIgnoreCase) ? throw new IOException("Broken.") : Memory.LinkTarget(path);

        public void Dispose() => _released.Set();

        private void Wait()
        {
            if (Hang)
            {
                _released.Wait(TimeSpan.FromSeconds(30));
            }
        }

        private string Note(string path)
        {
            lock (_asked)
            {
                _asked.Add(path);
            }

            return path;
        }
    }

    [Test]
    public async Task Find_clones_gives_up_on_a_drive_that_does_not_answer()
    {
        using var files = new Watched { Hang = true };
        using var clones = new TestClones();
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files) { FindTimeout = TimeSpan.FromMilliseconds(200) };

        var found = await service.FindClonesAsync([], [_root], CancellationToken.None);

        await Assert.That(found.Failed).IsTrue();
    }
}
