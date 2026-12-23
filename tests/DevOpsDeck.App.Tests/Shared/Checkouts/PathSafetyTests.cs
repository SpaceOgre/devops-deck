using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

/// <summary>Nothing is asked of the disk, and so of no server, about a path before it is checked.</summary>
public partial class PathSafetyTests
{
    private const string Share = "//attacker.invalid/share";

    private static readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "paths", "repo"));

    // Path.GetFullPath walks the real path on Windows when it holds ~, through any link: MemoryCheckoutFiles cannot see that.
    [Test]
    public async Task Only_the_disk_class_asks_the_disk_and_nothing_makes_a_path_full_by_asking()
    {
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceRoot(), "Shared", "Checkouts"), "*.cs"))
        {
            var disk = Path.GetFileName(file) == "DiskCheckoutFiles.cs";
            var lines = await File.ReadAllLinesAsync(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].TrimStart();
                if (!code.StartsWith("//", StringComparison.Ordinal) && (MakesFull().IsMatch(code) || (!disk && AsksDisk().IsMatch(code))))
                {
                    found.Add($"{Path.GetFileName(file)}:{i + 1}");
                }
            }
        }

        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task A_path_is_made_full_by_its_text()
    {
        var root = Path.GetPathRoot(_root)!;

        await Assert.That(LocalPaths.Full(Path.Combine(_root, "a", "..", ".", "b"))).IsEqualTo(Path.Combine(_root, "b"));
        await Assert.That(LocalPaths.Full("../x~1", _root)).IsEqualTo(Path.Combine(Path.GetDirectoryName(_root)!, "x~1"));
        await Assert.That(LocalPaths.Full(Path.Combine(root, "..", ".."))).IsEqualTo(root);
        await Assert.That(() => LocalPaths.Full("relative")).Throws<ArgumentException>();
    }

    [Test]
    public async Task A_short_looking_name_behind_a_link_to_a_share_asks_nothing_of_it()
    {
        var files = new Recording();
        files.Memory.AddLink(Path.Combine(_root, "evil"), Share);

        await Assert.That(RepoPath.TryResolve(files, _root, "/evil/a~1/x.cs", out _)).IsFalse();
        await Assert.That(files.Asked).DoesNotContain(p => p.Contains("a~1", StringComparison.Ordinal));
        await Assert.That(RepoPath.TryResolve(files, _root, "/a~1/x.cs", out _)).IsTrue();
    }

    [Test]
    [Arguments(@"\??\unc\server\share")]
    [Arguments(@"\??\GLOBALROOT\Device\Mup\server\share")]
    [Arguments(@"\??\Volume{00000000-0000-0000-0000-000000000000}\")]
    [Arguments(@"\??\\\?\Volume{00000000-0000-0000-0000-000000000000}\")]
    public async Task A_link_read_without_a_drive_is_refused(string substitute)
    {
        var target = ReparsePoint.Parse(Buffer(substitute, relative: false))!;
        var files = new Recording();
        files.Memory.AddLink(Path.Combine(_root, "evil"), target);

        await Assert.That(LocalPaths.IsNetwork(target)).IsTrue();
        await Assert.That(RepoPath.TryResolve(files, _root, "/evil/x.cs", out _)).IsFalse();
    }

    [Test]
    public async Task A_link_is_read_with_its_relative_mark()
    {
        await Assert.That(ReparsePoint.Parse(Buffer(@"UNC\x", relative: true))).IsEqualTo(@"UNC\x");
        await Assert.That(ReparsePoint.Parse(Buffer(@"\??\D:\src\a", relative: false))).IsEqualTo(@"D:\src\a");
        await Assert.That(ReparsePoint.Parse(Buffer("odd", relative: false))).IsEqualTo(@"\??\odd");
    }

    [Test]
    public async Task With_the_linked_folder_on_a_share_only_that_share_is_asked()
    {
        const string Mine = @"\\mine\code\repo";
        var files = new Recording();

        await Assert.That(LocalPaths.TryFromGit(files, @"\\attacker.invalid\share\x", Mine, Mine, out _)).IsFalse();
        await Assert.That(LocalPaths.Reachable(files, @"\\attacker.invalid\share\x", Mine)).IsFalse();
        await Assert.That(LocalPaths.TryFromGit(files, @"\\attacker.invalid\share", @"\\?\D:\repo", @"\\?\D:\repo", out _)).IsFalse();
        await Assert.That(files.Asked).IsEmpty();
        await Assert.That(LocalPaths.TryFromGit(files, @"\\mine\code\other", Mine, Mine, out _)).IsTrue();
    }

    [Test]
    public async Task A_worktree_counts_only_when_its_folder_points_back()
    {
        var files = new Recording();
        var other = Path.Combine(_root, "..", "other");
        foreach (var clone in new[] { _root, other })
        {
            files.Memory.AddFile(Path.Combine(clone, ".git", "HEAD"), "ref: refs/heads/main\n");
            files.Memory.AddFile(Path.Combine(clone, ".git", "config"), "[core]\n");
        }

        var entry = Path.Combine(_root, ".git", "worktrees", "w");
        files.Memory.AddFile(Path.Combine(entry, "gitdir"), Path.Combine(LocalPaths.Full(other), ".git") + "\n");
        files.Memory.AddFile(Path.Combine(entry, "HEAD"), "ref: refs/heads/feature\n");

        await Assert.That(GitFolder.Read(files, _root).Folder!.Worktrees(files).Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_workspace_file_goes_to_no_other_program()
    {
        var launcher = new EditorLauncher(new MemoryCheckoutFiles(), _ => Task.FromResult(true), () => true);

        var result = await launcher.OpenAsync(
            new EditorChoice(EditorKind.Program, Path.Combine(_root, "code.exe")), new EditorTarget(Path.Combine(_root, "a.code-workspace"), _root));

        await Assert.That(result.Started).IsFalse();
        await Assert.That(result.Problem).Contains("workspace");
    }

    [Test]
    public async Task A_search_given_up_on_stops()
    {
        using var files = new Recording { Hang = true };
        files.Memory.AddDirectory(Path.Combine(_root, "child"));
        using var clones = new TestClones();
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files) { FindTimeout = TimeSpan.FromMilliseconds(200) };

        var found = await service.FindClonesAsync([], [_root], CancellationToken.None);
        files.Dispose();
        await Task.Delay(500);

        await Assert.That(found.Failed).IsTrue();
        await Assert.That(files.HiddenAsks).IsEqualTo(0);
    }

    [Test]
    [Arguments("evil.")]
    [Arguments("evil ")]
    [Arguments("...")]
    public async Task A_name_Windows_would_trim_is_refused_in_a_path_and_in_a_link(string name)
    {
        var files = new Recording();
        files.Memory.AddLink(Path.Combine(_root, "link"), Path.Combine(_root, name));

        await Assert.That(LocalPaths.TryFromGit(files, Path.Combine(_root, name, "x"), _root, _root, out _)).IsFalse();
        await Assert.That(LocalPaths.Follow(files, _root, Path.Combine(_root, name, "x"), _ => true)).IsFalse();
        await Assert.That(LocalPaths.Follow(files, _root, Path.Combine(_root, "link", "x"), _ => true)).IsFalse();
        await Assert.That(files.Asked).IsEmpty();
        await Assert.That(LocalPaths.TryFromGit(files, "../.git", _root, _root, out _)).IsTrue();
    }

    [Test]
    public async Task A_long_path_keeps_its_server_behind_the_prefix()
    {
        var tail = new string('a', 300);

        await Assert.That(ReparsePoint.Opened(@"\\server\share\" + tail)).IsEqualTo(@"\\?\UNC\server\share\" + tail);
        await Assert.That(ReparsePoint.Opened("D:/" + tail)).IsEqualTo(@"\\?\D:\" + tail);
        await Assert.That(ReparsePoint.Opened(@"\\?\D:\" + tail)).IsEqualTo(@"\\?\D:\" + tail);
        await Assert.That(ReparsePoint.Opened(@"\\server\share")).IsEqualTo(@"\\server\share");
    }

    [Test]
    public async Task An_ordinary_file_folder_or_missing_name_is_no_link()
    {
        using var clones = new TestClones();
        var file = clones.Path("plain.txt");
        await File.WriteAllTextAsync(file, "x");
        var disk = new DiskCheckoutFiles();

        await Assert.That(disk.LinkTarget(file)).IsNull();
        await Assert.That(disk.LinkTarget(Path.GetDirectoryName(file)!)).IsNull();
        await Assert.That(disk.LinkTarget(clones.Path("gone"))).IsNull();
    }

    [Test]
    public async Task A_cancelled_search_stops()
    {
        using var files = new Recording { Hang = true };
        files.Memory.AddDirectory(Path.Combine(_root, "child"));
        using var clones = new TestClones();
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files);
        using var cancel = new CancellationTokenSource();

        var search = service.FindClonesAsync([], [_root], cancel.Token);
        await files.Asking.Task;
        await cancel.CancelAsync();
        await Assert.That(async () => await search).Throws<OperationCanceledException>();
        files.Dispose();
        await Task.Delay(500);

        await Assert.That(files.HiddenAsks).IsEqualTo(0);
    }

    [Test]
    public async Task One_bad_worktree_entry_hides_no_other()
    {
        var files = new Recording();
        AddClone(files.Memory, _root);
        files.Memory.AddFile(Path.Combine(_root, ".git", "worktrees", "a", "gitdir"), "C:name\n");
        var good = AddWorktree(files.Memory, _root, "b", Path.Combine(_root, ".git"));

        var worktrees = GitFolder.Read(files, _root).Folder!.Worktrees(files);

        await Assert.That(worktrees.Select(w => w.Folder)).Contains(good);
    }

    [Test]
    public async Task A_worktree_of_a_clone_linked_through_a_junction_counts()
    {
        var files = new Recording();
        var junction = Path.Combine(_root, "..", "junction");
        junction = LocalPaths.Full(junction);
        files.Memory.AddLink(junction, _root);
        AddClone(files.Memory, junction);
        // Git wrote the real folder into the worktree.
        var good = AddWorktree(files.Memory, junction, "w", Path.Combine(_root, ".git"));

        var worktrees = GitFolder.Read(files, junction).Folder!.Worktrees(files);

        await Assert.That(worktrees.Select(w => w.Folder)).Contains(good);
    }

    [Test]
    [Arguments("link/..", true)]
    [Arguments("../a/../b", true)]
    [Arguments("../../a/b", false)]
    [Arguments("./a", false)]
    public async Task Off_Windows_a_link_target_steps_back_only_at_its_start(string target, bool refused) =>
        await Assert.That(LocalPaths.StepsBackFromAName(target)).IsEqualTo(refused);

    [Test]
    [Arguments("open-in-editor")]
    [Arguments("open-folder-in-editor")]
    [Arguments("palette-enter")]
    [Arguments("Palette-Enter:browser")]
    public async Task An_action_argument_starts_a_program_only_in_fixture_mode(string name)
    {
        await Assert.That(AppArguments.RefusedAction(name, fixtureMode: false)).IsNotNull();
        await Assert.That(AppArguments.RefusedAction(name, fixtureMode: true)).IsNull();
    }

    private static void AddClone(MemoryCheckoutFiles files, string folder)
    {
        files.AddFile(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/main\n");
        files.AddFile(Path.Combine(folder, ".git", "config"), "[core]\n");
    }

    // A worktree beside the clone, whose .git file names the entry under gitDir.
    private static string AddWorktree(MemoryCheckoutFiles files, string clone, string name, string gitDir)
    {
        var folder = LocalPaths.Full(Path.Combine(_root, "..", "worktree-" + name));
        var entry = Path.Combine(clone, ".git", "worktrees", name);
        files.AddFile(Path.Combine(entry, "gitdir"), Path.Combine(folder, ".git") + "\n");
        files.AddFile(Path.Combine(entry, "HEAD"), "ref: refs/heads/feature\n");
        files.AddFile(Path.Combine(folder, ".git"), $"gitdir: {Path.Combine(gitDir, "worktrees", name)}\n");
        return folder;
    }

    private static byte[] Buffer(string substitute, bool relative)
    {
        var name = Encoding.Unicode.GetBytes(substitute);
        var data = new byte[20 + name.Length];
        BitConverter.TryWriteBytes(data, 0xA000000C);
        BitConverter.TryWriteBytes(data.AsSpan(10), (ushort)name.Length);
        BitConverter.TryWriteBytes(data.AsSpan(16), relative ? 1 : 0);
        name.CopyTo(data, 20);
        return data;
    }

    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DevOpsDeck.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "DevOpsDeck.App");
            }
        }

        throw new InvalidOperationException("The repository root (DevOpsDeck.slnx) was not found above the test's folder.");
    }

    [GeneratedRegex(@"Path\.GetFullPath|Path\.GetRelativePath")]
    private static partial Regex MakesFull();

    [GeneratedRegex(@"\b(File|Directory)\.|\b(FileInfo|DirectoryInfo|FileStream)\b")]
    private static partial Regex AsksDisk();

    /// <summary>The invented disk, noting what it is asked about; it can also not answer.</summary>
    private sealed class Recording : ICheckoutFiles, IDisposable
    {
        private readonly ManualResetEventSlim _released = new();
        private readonly List<string> _asked = [];

        public MemoryCheckoutFiles Memory { get; } = new();

        public bool Hang { get; init; }

        public TaskCompletionSource Asking { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int HiddenAsks { get; private set; }

        public IReadOnlyList<string> Asked => _asked;

        public bool DirectoryExists(string path)
        {
            if (Hang)
            {
                Asking.TrySetResult();
                _released.Wait(TimeSpan.FromSeconds(30));
            }

            return Memory.DirectoryExists(Note(path));
        }

        public bool FileExists(string path) => Memory.FileExists(Note(path));

        public byte[]? Read(string path, long maxBytes) => Memory.Read(Note(path), maxBytes);

        public IEnumerable<string> Directories(string path) => Memory.Directories(Note(path));

        public bool IsHidden(string directory)
        {
            HiddenAsks++;
            return Memory.IsHidden(directory);
        }

        public string? LinkTarget(string path) => Memory.LinkTarget(path);

        public void Dispose() => _released.Set();

        private string Note(string path)
        {
            _asked.Add(path);
            return path;
        }
    }
}
