using System.Net;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Code;

/// <summary>A file of a repository, and find in it as in a pull request's file.</summary>
public sealed class CodeFileTests
{
    private const string Validator = "/src/Orders.Api/Validation/OrderValidator.cs";
    private static readonly Guid _orders = CodePageTests.Repository(1);
    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task A_file_is_one_request_with_its_lines_and_colours()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        _watched.Clear();
        var page = await OpenAsync(phone, Validator);
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        var line = page.Rows.OfType<CodeRow>().Single(r => r.Number == "8");
        await Assert.That(line.Text).Contains("public bool IsValid(string code)");
        await Assert.That(line.Change).IsEqualTo(LineChange.None);
        await Assert.That(line.Tokens).IsNotEmpty();
        await Assert.That(page.Address!.AbsoluteUri).EndsWith("_git/orders-api?path=%2Fsrc%2FOrders.Api%2FValidation%2FOrderValidator.cs&version=GBmain");

        // The same file read again is the same list: nothing is drawn anew.
        var rows = page.Rows;
        await page.RefreshAsync();
        await Assert.That(page.Rows).IsSameReferenceAs(rows);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    [Arguments("/data/orders-2026.json", "This file is larger than 1 MB, so it is not shown here. The browser shows it.")]
    [Arguments("/docs/flow.png", "This is a binary file (12 bytes), so there is no text to show. The browser shows it.")]
    [Arguments("/data/empty.txt", "This file is empty.")]
    public async Task What_has_no_lines_to_show_says_why(string path, string words)
    {
        using var phone = _watched.Open();
        var page = await OpenAsync(phone, path);
        await Assert.That(page.Rows.Single()).IsEqualTo(new NoteRow(words));
        await Assert.That(page.Trouble).IsNull();
    }

    /// <summary>What is drawn at the last change is marks and rows of the same file.</summary>
    [Test]
    public async Task A_file_that_changed_under_an_open_find_is_marked_anew_before_it_is_drawn()
    {
        var content = "a needle\nb\na needle\n";
        using var phone = _watched.Open(path => Items(path, () => content));
        var page = await OpenAsync(phone, "/notes.txt");
        page.Find.Open();
        page.Find.Type("needle");
        await Assert.That(page.Find.Count).IsEqualTo("1 of 2");
        (int Rows, string Count, string Lines) drawn = default;
        page.Changed += () => drawn = (page.Rows.Count, page.Find.Count, string.Join(' ', page.Find.Lines.Keys.Select(k => k.Number)));
        content = "b\nb\nb\na needle\n";
        await page.RefreshAsync();
        await Assert.That(drawn).IsEqualTo((4, "1 of 1", "4"));
    }

    [Test]
    public async Task A_hit_beyond_what_is_shown_of_its_line_goes_to_that_line()
    {
        var content = "a needle\nb\n" + new string('x', FileRows.MaxLineCharacters) + " needle\n";
        using var phone = _watched.Open(path => Items(path, () => content));
        var search = phone.Session.Search();
        search.Type("needle");
        var page = phone.Session.CodeFile(new(_orders, "main", "/notes.txt", 3, content.LastIndexOf("needle", StringComparison.Ordinal)));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(page.Find.Target!.Value.Number).IsEqualTo("3");
        await Assert.That(page.Find.TargetPlace).IsNull();
        await Assert.That(page.Find.Count).IsEqualTo("1 match");
        await Assert.That(page.Find.CanMove).IsTrue();
        page.Find.Move(-1);
        await Assert.That(page.Find.Target.Value.Number).IsEqualTo("1");
        await Assert.That(page.Find.Count).IsEqualTo("1 of 1");
    }

    [Test]
    public async Task One_long_line_is_cut_and_says_so()
    {
        using var phone = _watched.Open();
        var page = await OpenAsync(phone, "/data/site.min.js");
        await Assert.That(page.Rows.OfType<CodeRow>().Single().Text.Length).IsEqualTo(FileRows.MaxLineCharacters);
        await Assert.That(page.Rows.OfType<NoteRow>().Last().Text).StartsWith("Line 1 goes on for");
    }

    [Test]
    public async Task Find_goes_round_every_place_and_marks_them()
    {
        using var phone = _watched.Open();
        var find = (await OpenAsync(phone, Validator)).Find;
        find.Open();
        find.Type("isvalid");
        await Assert.That(find.Count).IsEqualTo("1 of 3");
        await Assert.That(find.Target!.Value.Number).IsEqualTo("8");
        await Assert.That(find.Lines.Count).IsEqualTo(3);
        await Assert.That(find.Lines[find.Target.Value].Current).IsEqualTo(0);
        find.Move(-1);
        await Assert.That(find.Count).IsEqualTo("3 of 3");
        find.Move(1);
        await Assert.That(find.Count).IsEqualTo("1 of 3");
        find.Type("nowhere");
        await Assert.That(find.Count).IsEqualTo("No matches");
        await Assert.That(find.Lines).IsEmpty();
        find.Close();
        await Assert.That(find.Text).IsEmpty();
    }

    /// <summary>In a pull request's file the lines that were left out are looked through too.</summary>
    [Test]
    public async Task Find_in_a_pull_requests_file_opens_what_was_left_out()
    {
        using var phone = _watched.Open();
        var pullRequest = phone.Session.PullRequest(4821);
        await pullRequest.OpenAsync();
        FilePage? page = null;
        foreach (var file in pullRequest.Files.Value!.Shown)
        {
            page = phone.Session.File(4821, file.Path);
            await page.OpenAsync();
            if (page.Rows.OfType<GapRow>().Any())
            {
                break;
            }
        }

        await Assert.That(page!.Rows.OfType<GapRow>()).IsNotEmpty();
        await Assert.That(page.Rows).IsSameReferenceAs(page.Rows);
        page.Find.Open();
        await Assert.That(page.Rows.OfType<GapRow>()).IsEmpty();
        page.Find.Type("e");
        await Assert.That(page.Find.Current).IsEqualTo(0);
        await Assert.That(page.Find.Lines.Keys.All(k => page.Rows.OfType<CodeRow>().Any(r => r.Number == k.Number && r.Change == k.Change))).IsTrue();
    }

    [Test]
    [Arguments(8, null)]
    [Arguments(null, null)]
    public async Task A_hit_begins_at_its_line_with_the_word_marked(int? line, int? offset)
    {
        using var phone = _watched.Open();
        var search = phone.Session.Search();
        search.Type("IsValid path:src");
        var page = phone.Session.CodeFile(new(_orders, "main", Validator, line, offset ?? 0));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(page.Find.Target!.Value.Number).IsEqualTo("8");
        await Assert.That(page.Find.TargetPlace).IsNotNull();
        await Assert.That(page.Find.IsOpen).IsFalse();
        await Assert.That(page.Find.Moves).IsEqualTo(1);

        // Read again later, it does not jump.
        await page.RefreshAsync();
        await Assert.That(page.Find.Moves).IsEqualTo(1);
    }

    /// <summary>After Android stopped the app the word is gone (it is written nowhere), and the line is still known.</summary>
    [Test]
    public async Task Without_the_word_a_hit_still_begins_at_its_line()
    {
        using var phone = _watched.Open();
        var page = phone.Session.CodeFile(new(_orders, "main", Validator, Line: 8));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(page.Find.Target!.Value.Number).IsEqualTo("8");
        await Assert.That(page.Find.TargetPlace).IsNull();
        await Assert.That(page.Find.Lines).IsEmpty();
    }

    [Test]
    [Arguments("one\ntwo Word\nthree word", 8, null, 2)]
    [Arguments("one\r\ntwo Word\r\nthree word", 21, null, 3)]
    [Arguments("one\ntwo Word\nthree word", 5, null, 2)]
    [Arguments("one\ntwo Word\nthree word", null, 3, 3)]
    [Arguments("one\ntwo Word\nthree word", null, 99, 2)]
    [Arguments("one\ntwo", 1, null, null)]
    public async Task A_place_is_believed_only_when_the_word_is_there(string text, int? offset, int? line, int? found)
    {
        var place = CodeWords.Find(DiffText.FromString(text), ["word"], offset, line);
        await Assert.That(place?.Line).IsEqualTo(found);
    }

    [Test]
    [Arguments("IsValid", "IsValid")]
    [Arguments("class:Order AND \"is sold\" path:src/*", "Order sold is")]
    [Arguments("a", "")]
    public async Task The_words_of_a_search_are_without_its_operators(string searched, string words) =>
        await Assert.That(string.Join(' ', CodeWords.In(searched))).IsEqualTo(words);

    [Test]
    public async Task A_token_without_the_scope_says_which_one()
    {
        using var phone = _watched.Open(_ => new(HttpStatusCode.Forbidden));
        var page = await OpenAsync(phone, Validator);
        await Assert.That(page.Trouble!.Text).Contains("Code: Read");
    }

    private static HttpResponseMessage? Items(string path, Func<string> content) =>
        path.EndsWith("/items", StringComparison.Ordinal) ? new(HttpStatusCode.OK) { Content = new StringContent(content(), System.Text.Encoding.UTF8, "text/plain") } : null;

    private static async Task<CodeFilePage> OpenAsync(InventedPhone phone, string path)
    {
        var page = phone.Session.CodeFile(new(_orders, "main", path));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        return page;
    }
}
