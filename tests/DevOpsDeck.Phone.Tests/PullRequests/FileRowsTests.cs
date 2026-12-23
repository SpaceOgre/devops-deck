using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Tests.PullRequests;

/// <summary>Where a comment stands in a file: by the desktop's rules, and never under a line it is not about without saying so.</summary>
public sealed class FileRowsTests
{
    private const int Latest = 3;

    private static readonly ChangedFile _file = new("/src/Retry.cs", FileChangeKind.Edited, null);
    private static readonly ChangedFile _renamed = new("/src/Retry.cs", FileChangeKind.Renamed, "/src/Old.cs");

    [Test]
    public async Task A_comment_stands_under_its_line_on_its_side()
    {
        var rows = Rows(_file, Thread(1, DiffSide.Right, 2), Thread(2, DiffSide.Left, 2));
        await Assert.That(Above(rows, 1)).IsEqualTo("+2 two changed");
        await Assert.That(Above(rows, 2)).IsEqualTo("-2 two");
        await Assert.That(Shown(rows, 1).Where).IsNull();
        await Assert.That(Shown(rows, 2).Where).IsEqualTo("On the original");
    }

    [Test]
    public async Task A_comment_on_the_old_name_of_a_renamed_file_is_under_no_line()
    {
        var rows = Rows(_renamed, Thread(1, DiffSide.Right, 2) with { FilePath = "/src/Old.cs" });
        await Assert.That(rows[0]).IsEqualTo(new NoteRow(DiffThreads.EarlierHeading));
        await Assert.That(((ThreadRow)rows[1]).Where!).Contains("on src/Old.cs");
    }

    [Test]
    public async Task A_comment_on_the_original_of_another_version_is_under_no_line()
    {
        var thread = Thread(1, DiffSide.Left, 2);
        var rows = Rows(_file, thread with { Anchor = thread.Anchor! with { FirstIteration = 2, SecondIteration = 3 } });
        await Assert.That(rows[0]).IsEqualTo(new NoteRow(DiffThreads.EarlierHeading));
        await Assert.That(((ThreadRow)rows[1]).Where).IsEqualTo("Line 2 of the original in iteration 2");
    }

    [Test]
    public async Task A_comment_written_on_an_older_version_says_that_its_line_may_have_moved()
    {
        var thread = Thread(1, DiffSide.Right, 2);
        var rows = Rows(_file, thread with { Anchor = thread.Anchor! with { SecondIteration = 2 } });
        await Assert.That(Above(rows, 1)).IsEqualTo("+2 two changed");
        await Assert.That(Shown(rows, 1).Where).IsEqualTo("Written on iteration 2, the line may have moved");
    }

    [Test]
    public async Task A_comment_past_the_end_or_on_the_file_is_above_the_first_line()
    {
        var rows = Rows(_file, Thread(1, DiffSide.Right, 80), Thread(2, DiffSide.Right, 1) with { Anchor = null, Line = null });
        await Assert.That(rows[0]).IsEqualTo(Shown(rows, 2));
        await Assert.That(Shown(rows, 2).Where).IsEqualTo("On the file");
        await Assert.That(rows[1]).IsEqualTo(new NoteRow(DiffThreads.EarlierHeading));
        await Assert.That(((ThreadRow)rows[2]).Where).IsEqualTo("Line 80, past the end of this version");
        await Assert.That(rows.OfType<ThreadRow>().Count()).IsEqualTo(2);
    }

    /// <summary>Azure DevOps' paths tell cases apart, and so does the desktop.</summary>
    [Test]
    public async Task A_comment_on_a_path_with_another_case_is_on_another_file() =>
        await Assert.That(Rows(_file, Thread(1, DiffSide.Right, 2) with { FilePath = "/SRC/Retry.cs" }).OfType<ThreadRow>()).IsEmpty();

    [Test]
    public async Task A_file_without_a_diff_has_all_its_comments_with_their_lines()
    {
        var loaded = LoadFileDiff.Compare(_file, [0, 1, 2], [0, 1, 3], 0, CancellationToken.None);
        var rows = FileRows.Build(loaded, [Thread(1, DiffSide.Right, 2)], Latest, new HashSet<int>());
        await Assert.That(Shown(rows, 1).Where).IsEqualTo("src/Retry.cs, line 2");
    }

    [Test]
    public async Task A_line_of_a_minified_file_is_cut_and_says_so()
    {
        // The last character that would show takes two.
        var text = new string('x', FileRows.MaxLineCharacters - 1) + "\U0001F600" + new string('y', 200_000);
        var file = new ChangedFile("/dist/app.js", FileChangeKind.Edited, null);
        var loaded = LoadFileDiff.Compare(file, "a"u8.ToArray(), Encoding.UTF8.GetBytes(text), 0, CancellationToken.None);
        var rows = FileRows.Build(loaded, [], Latest, new HashSet<int>()).ToList();
        var line = rows.OfType<CodeRow>().Single(r => r.Change == LineChange.Added);
        await Assert.That(line.Text).IsEqualTo(new string('x', FileRows.MaxLineCharacters - 1));
        await Assert.That(line.Words.All(w => w.Start < line.Text.Length)).IsTrue();
        await Assert.That(((NoteRow)rows[rows.IndexOf(line) + 1]).Text).IsEqualTo("Line 1 goes on for 200,002 more characters, which are not shown here");
    }

    private static List<FileRow> Rows(ChangedFile file, params PullRequestThread[] threads)
    {
        var loaded = LoadFileDiff.Compare(file, "one\ntwo\nthree\n"u8.ToArray(), "one\ntwo changed\nthree\n"u8.ToArray(), 0, CancellationToken.None);
        return [.. FileRows.Build(loaded, threads, Latest, new HashSet<int>())];
    }

    private static ThreadRow Shown(IReadOnlyList<FileRow> rows, int id) => rows.OfType<ThreadRow>().Single(r => r.Thread.Id == id);

    private static string Above(List<FileRow> rows, int id)
    {
        var code = (CodeRow)rows[rows.IndexOf(Shown(rows, id)) - 1];
        return $"{(code.Change == LineChange.Added ? "+" : code.Change == LineChange.Removed ? "-" : " ")}{code.Number} {code.Text}";
    }

    private static PullRequestThread Thread(int id, DiffSide side, int line) =>
        new(id, ThreadStatus.Active, "/src/Retry.cs", line, [new ThreadComment(1, "Noor Sample", "Text", null)])
        {
            Anchor = new DiffThreadAnchor("/src/Retry.cs", side, line, 1, line, 5, 7, 1, Latest),
        };
}
