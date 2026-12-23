using System.Text;
using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

public class RepoPathTests
{
    private static readonly string _root = Path.Combine(Path.GetTempPath(), "repo");

    [Test]
    [Arguments("/src/Export/RetryBudget.cs")]
    [Arguments("/a b/c#d/100%/å ä ö.cs")]
    [Arguments("/.editorconfig")]
    [Arguments("/console.cs")]
    public async Task An_ordinary_path_is_inside_the_folder(string path)
    {
        await Assert.That(RepoPath.TryResolve(_root, path, out var full)).IsTrue();
        await Assert.That(full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).IsTrue();
    }

    [Test]
    [Arguments("")]
    [Arguments("/")]
    [Arguments("src/a.cs")]
    [Arguments("//server/share/a.cs")]
    [Arguments("/../a.cs")]
    [Arguments("/src/../../a.cs")]
    [Arguments("/src/./a.cs")]
    [Arguments("/src//a.cs")]
    [Arguments("/src/a.cs.")]
    [Arguments("/src/a.cs ")]
    [Arguments("/src/-rf")]
    [Arguments("/C:/Windows/a.cs")]
    [Arguments("/src/a.cs:stream")]
    [Arguments("/src\\..\\a.cs")]
    [Arguments("/src/a\nb.cs")]
    [Arguments("/src/a\u202Ecs.exe")]
    [Arguments("/src/a\u2066b.cs")]
    [Arguments("/CON")]
    [Arguments("/src/nul.txt")]
    [Arguments("/src/COM1.cs")]
    [Arguments("/src/com¹")]
    [Arguments("/src/conin$")]
    [Arguments("/src/aux .h")]
    public async Task A_way_out_or_a_misleading_name_is_refused(string path)
    {
        await Assert.That(RepoPath.TryResolve(_root, path, out var full)).IsFalse();
        await Assert.That(full).IsEmpty();
    }

    [Test]
    public async Task A_relative_root_is_refused()
    {
        await Assert.That(RepoPath.TryResolve("repo", "/a.cs", out _)).IsFalse();
    }

    [Test]
    public async Task A_link_that_leaves_the_folder_is_refused_and_one_that_stays_is_not()
    {
        var files = new MemoryCheckoutFiles();
        files.AddFile(Path.Combine(_root, "src", "a.cs"), Encoding.UTF8.GetBytes("a"));
        files.AddFile(Path.Combine(_root, "out", "secret.txt"), "s");
        files.AddFile(Path.Combine(_root, "in", "b.cs"), "b");
        files.AddLink(Path.Combine(_root, "out"), Path.Combine(Path.GetTempPath(), "elsewhere"));
        files.AddLink(Path.Combine(_root, "in"), Path.Combine(_root, "src"));

        await Assert.That(RepoPath.TryResolve(files, _root, "/out/secret.txt", out _)).IsFalse();
        await Assert.That(RepoPath.TryResolve(files, _root, "/in/b.cs", out _)).IsTrue();
        await Assert.That(RepoPath.TryResolve(files, _root, "/src/a.cs", out _)).IsTrue();
        await Assert.That(RepoPath.TryResolve(files, _root, "/src/new.cs", out _)).IsTrue();
    }

    [Test]
    [Arguments("a\nb\nc\n")]
    [Arguments("a\r\nb\r\nc\r\n")]
    public async Task A_blob_matches_as_it_is_or_with_crlf_made_lf(string local)
    {
        // git hash-object of "a\nb\nc\n".
        var lf = BlobId.Of(Encoding.UTF8.GetBytes("a\nb\nc\n"));

        await Assert.That(BlobId.Matches(Encoding.UTF8.GetBytes(local), lf)).IsTrue();
        await Assert.That(BlobId.Matches(Encoding.UTF8.GetBytes(local), lf.ToUpperInvariant())).IsTrue();
        await Assert.That(BlobId.Matches(Encoding.UTF8.GetBytes(local + "d"), lf)).IsFalse();
    }

    [Test]
    public async Task A_blob_id_is_gits()
    {
        await Assert.That(BlobId.Of([])).IsEqualTo("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391");
        await Assert.That(BlobId.Of(Encoding.UTF8.GetBytes("hello\n"))).IsEqualTo("ce013625030ba8dba906f756967f9e9ca394464a");
    }
}
