using System.Net;
using System.Text;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// Builds - Get Build Log through <see cref="BuildClient.GetLogTailAsync"/> and <see cref="AdoHttp.GetTextTailAsync"/>:
/// the address built from ids, a bounded read that keeps the tail, and the same errors as JSON reads.
/// </summary>
public class BuildLogTests
{
    private static readonly TextTailLimits _limits = new(MaxLines: 5, MaxKeptBytes: 1_000_000, MaxLineChars: 40, MaxDownloadBytes: 1_000_000);

    private static string Lines(int count, int from = 1) =>
        string.Concat(Enumerable.Range(from, count).Select(i => $"line {i}\r\n"));

    [Test]
    public async Task Reads_the_log_by_ids_on_the_organisation_and_asks_for_text()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, Lines(3), "text/plain");

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(request.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9117/logs/14?api-version=7.1");
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
        await Assert.That(tail.Lines).IsEquivalentTo(["line 1", "line 2", "line 3"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tail.FirstLine).IsEqualTo(1);
        await Assert.That(tail.TotalLines).IsEqualTo(3);
        await Assert.That(tail.LeftOut).IsEqualTo(0);
    }

    [Test]
    public async Task Sends_text_plain_as_the_accept_header()
    {
        var ado = new TestAdo();
        string? accept = null;
        ado.Handler.Respond(request =>
        {
            accept = string.Join(",", request.Headers.Accept.Select(a => a.MediaType));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("x", Encoding.UTF8, "text/plain") };
        });

        await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits);

        await Assert.That(accept).IsEqualTo("text/plain");
    }

    [Test]
    public async Task Keeps_only_the_last_lines_and_counts_what_was_left_out()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, Lines(12), "text/plain");

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits);

        await Assert.That(tail.Lines).IsEquivalentTo(["line 8", "line 9", "line 10", "line 11", "line 12"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tail.FirstLine).IsEqualTo(8);
        await Assert.That(tail.TotalLines).IsEqualTo(12);
        await Assert.That(tail.LeftOut).IsEqualTo(7);
        await Assert.That(tail.ReachedDownloadCap).IsFalse();
    }

    [Test]
    public async Task Cuts_a_long_line_and_counts_it()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "short\n" + new string('x', 100) + "\n", "text/plain");

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits);

        await Assert.That(tail.Lines[1]).IsEqualTo(new string('x', 40) + "…");
        await Assert.That(tail.CutLines).IsEqualTo(1);
    }

    [Test]
    public async Task Past_the_download_cap_reads_the_line_count_then_only_the_last_lines()
    {
        var ado = new TestAdo();
        var limits = _limits with { MaxDownloadBytes = 64 };
        ado.Handler
            .Respond(HttpStatusCode.OK, Lines(200), "text/plain")
            .RespondJson("""{ "count": 2, "value": [ { "id": 13, "lineCount": 5 }, { "id": 14, "lineCount": 200 } ] }""")
            .Respond(HttpStatusCode.OK, Lines(5, from: 196), "text/plain");

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, limits);

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(3);
        await Assert.That(ado.Handler.Requests[1].Uri.AbsolutePath).IsEqualTo("/contoso-test/Sample%20Project/_apis/build/builds/9117/logs");
        await Assert.That(ado.Handler.Requests[2].Uri.Query).IsEqualTo("?startLine=196&endLine=200&api-version=7.1");
        await Assert.That(tail.Lines).IsEquivalentTo(["line 196", "line 197", "line 198", "line 199", "line 200"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tail.FirstLine).IsEqualTo(196);
        await Assert.That(tail.TotalLines).IsEqualTo(200);
    }

    /// <summary>
    /// Whatever the lengths of its lines, the end of a log over the cap is its end, in a few requests: lines alike, long ones
    /// last, a long one first, and all of them long.
    /// </summary>
    [Test]
    [Arguments("alike", 3)]
    [Arguments("long last", 5)]
    [Arguments("long first", 3)]
    [Arguments("few and long", 4)]
    public async Task Past_the_download_cap_the_end_is_the_end(string kind, int requests)
    {
        var limits = new TextTailLimits(MaxLines: 1_000, MaxKeptBytes: 20_000, MaxLineChars: 4_000, MaxDownloadBytes: 20_000);
        string[] lines = kind switch
        {
            "alike" => [.. Enumerable.Range(1, 3_000).Select(i => $"{i} {new string('x', 90)}")],
            "long last" => [.. Enumerable.Range(1, 3_000).Select(i => $"{i} {new string('x', i > 2_900 ? 3_000 : 2)}")],
            "long first" => [.. Enumerable.Range(1, 60).Select(i => $"{i} {new string('x', i == 1 ? 50_000 : 5)}")],
            _ => [.. Enumerable.Range(1, 40).Select(i => $"{i} {new string('x', 3_000)}")],
        };
        var ado = Serve(lines);

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, limits);

        await Assert.That(tail.Lines[^1]).IsEqualTo(lines[^1]);
        await Assert.That(tail.ReachedDownloadCap).IsFalse();
        await Assert.That(tail.TotalLines).IsEqualTo(lines.Length);
        await Assert.That(tail.Lines[0]).StartsWith($"{tail.FirstLine} ");
        await Assert.That(tail.Lines.Count).IsEqualTo(lines.Length - (int)tail.LeftOut);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(requests);
        await Assert.That(requests).IsLessThanOrEqualTo(2 + BuildClient.MostTailReads);
    }

    /// <summary>One line longer than all that is read: its beginning, with its own number, and no endless reading.</summary>
    [Test]
    [Arguments(1)]
    [Arguments(5_000)]
    public async Task A_last_line_longer_than_the_cap_shows_its_beginning(int count)
    {
        var limits = new TextTailLimits(MaxLines: 1_000, MaxKeptBytes: 20_000, MaxLineChars: 400, MaxDownloadBytes: 20_000);
        string[] lines = [.. Enumerable.Range(1, count).Select(i => $"{i} {new string('x', i == count ? 90_000 : 20)}")];
        var ado = Serve(lines);

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, limits);

        await Assert.That(tail.Lines.Count).IsEqualTo(1);
        await Assert.That(tail.Lines[0]).StartsWith($"{count} xxx");
        await Assert.That(tail.FirstLine).IsEqualTo(count);
        await Assert.That(tail.ReachedDownloadCap).IsTrue();
        await Assert.That(ado.Handler.Requests.Count).IsLessThanOrEqualTo(2 + BuildClient.MostTailReads);
    }

    [Test]
    public async Task The_reader_stops_at_the_cap_and_only_there()
    {
        async Task<TextTail> Read(string text, long cap)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            return (await TextTailReader.ReadAsync(stream, _limits with { MaxDownloadBytes = cap }, CancellationToken.None)).Tail;
        }

        // As long as the cap is not over it.
        var whole = await Read("ab\ncd\nef", 8);
        await Assert.That((whole.Lines.Count, whole.ReachedDownloadCap)).IsEqualTo((3, false));

        // The line that was cut through is left out; alone, its beginning is kept.
        var cut = await Read("ab\ncd\nefgh", 8);
        await Assert.That((string.Join(',', cut.Lines), cut.TotalLines, cut.ReachedDownloadCap)).IsEqualTo(("ab,cd", 2L, true));
        var one = await Read(new string('x', 100), 8);
        await Assert.That((string.Join(',', one.Lines), one.ReachedDownloadCap)).IsEqualTo((new string('x', 8), true));
    }

    // Answers as Azure DevOps does: the list of logs, the whole log, or the lines asked for.
    private static TestAdo Serve(string[] lines)
    {
        var ado = new TestAdo();
        for (var i = 0; i < 12; i++)
        {
            ado.Handler.Respond(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/logs", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent($$"""{ "count": 1, "value": [ { "id": 14, "lineCount": {{lines.Length}} } ] }""", Encoding.UTF8, "application/json"),
                    };
                }

                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                var asked = query["startLine"] is { } start
                    ? lines[(int.Parse(start, System.Globalization.CultureInfo.InvariantCulture) - 1)..int.Parse(query["endLine"]!, System.Globalization.CultureInfo.InvariantCulture)]
                    : lines;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Join("\r\n", asked), Encoding.UTF8, "text/plain") };
            });
        }

        return ado;
    }

    [Test]
    public async Task Past_the_download_cap_without_a_line_count_keeps_what_was_read()
    {
        var ado = new TestAdo();
        var limits = _limits with { MaxDownloadBytes = 64 };
        ado.Handler
            .Respond(HttpStatusCode.OK, Lines(200), "text/plain")
            .RespondJson("""{ "count": 0, "value": [] }""");

        var tail = await new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, limits);

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(tail.ReachedDownloadCap).IsTrue();
        await Assert.That(tail.Lines.Count).IsLessThanOrEqualTo(5);
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, AdoErrorKind.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden, AdoErrorKind.Forbidden)]
    [Arguments(HttpStatusCode.NotFound, AdoErrorKind.NotFound)]
    [Arguments(HttpStatusCode.InternalServerError, AdoErrorKind.Server)]
    public async Task A_failure_is_an_AdoApiException_of_its_kind(HttpStatusCode status, AdoErrorKind kind)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(status, """{ "message": "no such log", "typeKey": "BuildLogNotFoundException" }""");

        var exception = await Assert.ThrowsAsync<AdoApiException>(() => new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits));

        await Assert.That(exception!.Kind).IsEqualTo(kind);
    }

    [Test]
    public async Task A_203_is_a_sign_in()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.NonAuthoritativeInformation, "<html><body>Sign in</body></html>", "text/html");

        var exception = await Assert.ThrowsAsync<AdoApiException>(() => new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits));

        await Assert.That(exception!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    [Arguments("text/html")]
    [Arguments("text/plain")]
    public async Task An_html_page_is_a_sign_in_and_its_text_is_not_kept(string mediaType)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "  <!DOCTYPE html><html><body>Sign in to your account</body></html>", mediaType);

        var exception = await Assert.ThrowsAsync<AdoApiException>(() => new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, 14, _limits));

        await Assert.That(exception!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(exception.Message).DoesNotContain("Sign in to your account");
    }

    [Test]
    public async Task A_negative_log_id_is_refused_before_anything_is_sent()
    {
        var ado = new TestAdo();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new BuildClient(ado.Http).GetLogTailAsync("Sample Project", 9117, -1, _limits));
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_reader_ends_lines_on_cr_lf_and_cr_and_reads_a_byte_order_mark()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("a\r\nb\rc\nd")).ToArray();
        using var stream = new MemoryStream(bytes);

        var result = await TextTailReader.ReadAsync(stream, _limits, CancellationToken.None);

        await Assert.That(result.LooksLikeHtml).IsFalse();
        await Assert.That(result.Tail.Lines).IsEquivalentTo(["a", "b", "c", "d"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_reader_keeps_the_tail_within_the_byte_cap()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Lines(10)));

        var result = await TextTailReader.ReadAsync(stream, _limits with { MaxLines = 100, MaxKeptBytes = 30 }, CancellationToken.None);

        await Assert.That(result.Tail.Lines[^1]).IsEqualTo("line 10");
        await Assert.That(result.Tail.Lines.Count).IsLessThan(10);
        await Assert.That(result.Tail.TotalLines).IsEqualTo(10);
        await Assert.That(result.Tail.FirstLine).IsEqualTo(10 - result.Tail.Lines.Count + 1);
    }
}
