using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Logging;

/// <summary>
/// <see cref="FileAppLog"/>: one line per entry (UTC time, level, area, message), written off the caller's thread, kept
/// on dispose, rolled at about 1 MB into three files, and never throwing into the app.
/// </summary>
public class FileAppLogTests
{
    [Test]
    public async Task A_line_holds_the_utc_time_level_area_and_message()
    {
        using var folder = new TempFolder();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 9, 30, 5, 120, TimeSpan.FromHours(1)));
        var log = new FileAppLog(folder.Path, time);

        log.Info("app", "Started.");
        log.Warning("ado", "GET _apis/projects: HTTP 401, Unauthorized");
        log.Error("app", "Unhandled InvalidOperationException: two\nlines");
        log.Dispose();

        var lines = await File.ReadAllLinesAsync(log.FilePath);
        await Assert.That(string.Join("|", lines)).IsEqualTo(
            "2026-12-14T08:30:05.120Z INFO  app: Started.|"
            + "2026-12-14T08:30:05.120Z WARN  ado: GET _apis/projects: HTTP 401, Unauthorized|"
            + "2026-12-14T08:30:05.120Z ERROR app: Unhandled InvalidOperationException: two lines");
    }

    [Test]
    public async Task Lines_after_a_restart_are_appended()
    {
        using var folder = new TempFolder();
        var first = new FileAppLog(folder.Path);
        first.Info("app", "one");
        first.Dispose();
        var second = new FileAppLog(folder.Path);
        second.Info("app", "two");
        second.Dispose();

        var lines = await File.ReadAllLinesAsync(second.FilePath);
        await Assert.That(lines).Count().IsEqualTo(2);
    }

    [Test]
    public async Task The_file_rolls_at_about_1_mb_and_three_files_are_kept()
    {
        using var folder = new TempFolder();
        var log = new FileAppLog(folder.Path);
        var message = new string('x', 400);

        // About 4.5 MB in all: the current file and two before it stay, each at most 1 MB.
        for (var i = 0; i < 10_000; i++)
        {
            log.Info("test", $"{i:D5} {message}");
        }

        log.Dispose();

        var files = string.Join(",", Directory.GetFiles(folder.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        await Assert.That(files).IsEqualTo("devopsdeck.1.log,devopsdeck.2.log,devopsdeck.log");
        foreach (var file in Directory.GetFiles(folder.Path))
        {
            await Assert.That(new FileInfo(file).Length).IsLessThanOrEqualTo(FileAppLog.MaxFileBytes);
        }

        // The newest line is in the current file, and the lines before it in .1.
        await Assert.That(File.ReadAllLines(log.FilePath)[^1]).Contains("09999 ");
        await Assert.That(File.ReadAllText(Path.Combine(folder.Path, "devopsdeck.1.log"))).DoesNotContain("09999 ");
    }

    [Test]
    public async Task A_folder_that_cannot_be_written_loses_its_lines_without_throwing()
    {
        using var folder = new TempFolder();
        var blocked = folder.File("not-a-folder");
        await File.WriteAllTextAsync(blocked, "a file where the folder should be");
        var log = new FileAppLog(blocked);

        log.Info("app", "lost");
        log.Dispose();
        log.Info("app", "after dispose");
        log.Dispose();

        await Assert.That(await File.ReadAllTextAsync(blocked)).IsEqualTo("a file where the folder should be");
    }

    [Test]
    [Arguments("Authorization: Basic OmZha2UtcGF0LTAxMjM0NTY3ODk=", "Authorization: Basic [redacted]")]
    [Arguments("bearer eyJhbGciOi.eyJzdWIi.c2lnbg", "bearer [redacted]")]
    [Arguments("opened https://dev.azure.com/o/_apis/x?token=abc&b=c now", "opened https://dev.azure.com/o/_apis/x?[query left out] now")]
    public async Task Credentials_and_query_strings_are_taken_out_of_any_message(string message, string expected)
    {
        await Assert.That(LogText.Clean(message)).IsEqualTo(expected);
    }
}
