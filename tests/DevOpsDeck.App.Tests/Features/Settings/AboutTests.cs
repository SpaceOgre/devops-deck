using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

public sealed class AboutTests
{
    private const string Sha = "2453aa1b8d9592422afdaa66637b8b64870f62a2";

    [Test]
    [Arguments($"1.0.0+{Sha}", "1.0.0", "2453aa1")]
    [Arguments("1.0.0", "1.0.0", null)]
    [Arguments("1.0.0-rc.1+build.5", "1.0.0-rc.1", null)]
    [Arguments("1.0.0+2453a", "1.0.0", null)]
    [Arguments("", "0.0.0", null)]
    public async Task The_build_is_its_version_and_seven_characters_of_its_commit(string informational, string version, string? commit) =>
        await Assert.That(AboutVersion.Of(informational)).IsEqualTo(new AboutVersion(version, commit));

    [Test]
    public async Task The_version_details_hold_the_app_the_build_and_the_system_and_nothing_else()
    {
        await Assert.That(VersionDetails.Text("DevOpsDeck for Windows", new("1.0.0", "2453aa1"), "Microsoft Windows 10.0.26300"))
            .IsEqualTo("DevOpsDeck for Windows\nVersion: 1.0.0\nCommit: 2453aa1\nSystem: Microsoft Windows 10.0.26300");
        await Assert.That(VersionDetails.Text("DevOpsDeck for Android", new("1.0.0", null), "Android 16 (API 36)", "Acme Phone 1"))
            .IsEqualTo("DevOpsDeck for Android\nVersion: 1.0.0\nSystem: Android 16 (API 36)\nDevice: Acme Phone 1");
    }

    [Test]
    public async Task The_links_go_to_the_project_on_GitHub_with_nothing_filled_in()
    {
        await Assert.That(ProjectAddresses.NewIssue.AbsoluteUri).IsEqualTo("https://github.com/SpaceOgre/devops-deck/issues/new");
        await Assert.That(ProjectAddresses.WhatIsNew("1.0.0", isRelease: true).AbsoluteUri).IsEqualTo("https://github.com/SpaceOgre/devops-deck/releases/tag/v1.0.0");
        await Assert.That(ProjectAddresses.WhatIsNew("1.0.0", isRelease: false)).IsEqualTo(ProjectAddresses.Releases);
    }

    [Test]
    public async Task Copy_puts_the_details_on_the_clipboard_and_each_link_opens_in_the_browser()
    {
        using var test = new TestServices();
        var navigator = new RecordingNavigator();
        using var about = new AboutSettingsViewModel(test.Services, navigator);

        await about.CopyDetailsCommand.ExecuteAsync(null);
        await about.OpenWhatIsNewCommand.ExecuteAsync(null);
        await about.OpenSourceCodeCommand.ExecuteAsync(null);
        await about.OpenReportCommand.ExecuteAsync(null);

        await Assert.That(about.Details).StartsWith($"DevOpsDeck for Windows\nVersion: {AppVersion.Current}\n").Or.StartsWith($"DevOpsDeck for macOS\nVersion: {AppVersion.Current}\n");
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo([about.Details]);
        await Assert.That(test.Launcher.Opened).IsEquivalentTo([ProjectAddresses.Releases, ProjectAddresses.Repository, ProjectAddresses.NewIssue]);
    }

    [Test]
    public async Task The_licences_the_app_holds_have_a_part_for_the_app_and_for_each_heading_of_the_notices()
    {
        var sections = LicenceText.Of(typeof(LicencesTab).Assembly);
        var notices = await File.ReadAllLinesAsync(Path.Combine(Root, "THIRD-PARTY-NOTICES.md"));

        // A line that begins "## " inside a licence text is that text's own, not a heading of the notices.
        var fenced = false;
        List<string> headings = [];
        foreach (var line in notices)
        {
            if (line.StartsWith("~~~~", StringComparison.Ordinal))
            {
                fenced = !fenced;
            }
            else if (!fenced && line.StartsWith("## ", StringComparison.Ordinal))
            {
                headings.Add(line[3..]);
            }
        }

        await Assert.That(sections.Select(s => s.Title)).IsEquivalentTo(["DevOpsDeck", .. headings]);
        await Assert.That(sections.Single(s => s.Title == "Avalonia").Packages).Contains(p => p.StartsWith("Avalonia ", StringComparison.Ordinal));
        await Assert.That(sections.SelectMany(s => s.Texts).Max(t => t.Split('\n').Length)).IsLessThanOrEqualTo(LicenceText.PieceLines);
    }

    /// <summary>Joining the lines of a licence changes where it breaks and nothing else: every word, in its order.</summary>
    [Test]
    public async Task No_word_of_a_licence_text_is_lost_or_changed()
    {
        var licence = await File.ReadAllTextAsync(Path.Combine(Root, "LICENSE"));
        var notices = await File.ReadAllTextAsync(Path.Combine(Root, "THIRD-PARTY-NOTICES.md"));
        var sections = LicenceText.Read(licence, notices);

        await Assert.That(Words(string.Join('\n', sections[0].Texts))).IsEquivalentTo(Words(licence), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var shown = Words(string.Join('\n', sections.Skip(1).SelectMany(s => s.Texts))).ToList();
        var next = 0;
        var fenced = false;
        foreach (var line in notices.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("~~~~", StringComparison.Ordinal))
            {
                fenced = !fenced;
            }
            else if (fenced)
            {
                foreach (var word in Words(line))
                {
                    next = shown.IndexOf(word, next) + 1;
                    if (next == 0)
                    {
                        Assert.Fail($"'{word}' of a licence text is not shown: {line}");
                    }
                }
            }
        }
    }

    [Test]
    public async Task The_licences_open_beside_and_copy_all_of_them()
    {
        using var test = new TestServices();
        using var tab = new LicencesTab(test.Services);

        tab.OnShown();
        await tab.Loaded;
        var licences = (LicencesViewModel)tab.Content;

        await Assert.That(licences.Rows.OfType<LicenceHeading>().First().Text).IsEqualTo("DevOpsDeck");
        await Assert.That(tab.StartAction(CopyActions.IdName)).IsTrue();
        await Assert.That(test.Clipboard.Copied.Single()).Contains("MIT License").And.Contains("Apache License");
    }

    private static string Root => Path.GetFullPath(Path.Combine(AppSources.Folders()[0], "..", ".."));

    private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
