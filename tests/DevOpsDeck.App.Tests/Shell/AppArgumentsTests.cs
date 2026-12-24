using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Gallery;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

public class AppArgumentsTests
{
    [Test]
    public async Task Defaults_without_arguments()
    {
        var arguments = AppArguments.Parse([]);

        await Assert.That(arguments.Gallery).IsEqualTo(GalleryPage.None);
        await Assert.That(arguments.Theme).IsNull();
        await Assert.That(arguments.View).IsNull();
        await Assert.That(arguments.ScreenshotPath).IsNull();
        await Assert.That(arguments.ScreenshotFullHeight).IsFalse();
        await Assert.That(arguments.Errors).IsEmpty();
        await Assert.That(AppArguments.Parse(null).Gallery).IsEqualTo(GalleryPage.None);
    }

    [Test]
    public async Task No_profile_starts_fixture_mode_without_its_profile()
    {
        await Assert.That(AppArguments.Parse([]).NoProfile).IsFalse();
        await Assert.That(AppArguments.Parse(["--fixtures", "fixtures/default", "--no-profile"]).NoProfile).IsTrue();
        await Assert.That(AppArguments.Parse([]).NoConnection).IsFalse();
        await Assert.That(AppArguments.Parse(["--fixtures", "fixtures/default", "--no-connection"]).NoConnection).IsTrue();
    }

    [Test]
    public async Task Now_moves_the_fixture_clock_and_only_in_fixture_mode()
    {
        var now = AppArguments.Parse(["--fixtures", "fixtures/default", "--now", "2026-12-24T09:30:00Z"]);
        await Assert.That(now.Now).IsEqualTo(new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero));
        await Assert.That(now.Errors).IsEmpty();
        // A time without an offset is UTC.
        await Assert.That(AppArguments.Parse(["--fixtures", "f", "--now", "2026-12-24T09:30"]).Now).IsEqualTo(new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero));
        await Assert.That(AppArguments.Parse(["--fixtures", "f", "--now", "soon"]).Errors.Single()).StartsWith("--now: expected an ISO 8601 time");
        await Assert.That(AppArguments.Parse(["--now", "2026-12-24T09:30:00Z"]).Errors.Single()).StartsWith("--now: only with --fixtures");
    }

    [Test]
    public async Task Gallery_alone_is_the_full_page()
    {
        await Assert.That(AppArguments.Parse(["--gallery"]).Gallery).IsEqualTo(GalleryPage.Full);
        await Assert.That(AppArguments.Parse(["--gallery", "--theme", "dark"]).Gallery).IsEqualTo(GalleryPage.Full);
    }

    [Test]
    public async Task Gallery_takes_a_page()
    {
        await Assert.That(AppArguments.Parse(["--gallery", "composite"]).Gallery).IsEqualTo(GalleryPage.Composite);
        await Assert.That(AppArguments.Parse(["--gallery", "rows"]).Gallery).IsEqualTo(GalleryPage.Rows);
        await Assert.That(AppArguments.Parse(["--gallery", "details"]).Gallery).IsEqualTo(GalleryPage.Details);
        await Assert.That(AppArguments.Parse(["--gallery", "FULL"]).Gallery).IsEqualTo(GalleryPage.Full);
    }

    [Test]
    public async Task Action_names_an_action_to_start_once_the_page_has_loaded()
    {
        // Kept as typed: names match without case, and a comment (comment:Checked the notes) keeps its own.
        await Assert.That(AppArguments.Parse(["--view", "pullrequests", "--action", "Approve"]).Action).IsEqualTo("Approve");
        await Assert.That(AppArguments.Parse(["--action"]).Errors).Count().IsEqualTo(1);
        await Assert.That(AppArguments.Parse(null).Action).IsNull();
    }

    [Test]
    public async Task Unknown_gallery_page_is_an_error()
    {
        var arguments = AppArguments.Parse(["--gallery", "colours"]);

        await Assert.That(arguments.Gallery).IsEqualTo(GalleryPage.None);
        await Assert.That(arguments.Errors).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("dark", ThemePreference.Dark)]
    [Arguments("Light", ThemePreference.Light)]
    [Arguments("system", ThemePreference.System)]
    public async Task Theme_override(string value, ThemePreference expected)
    {
        await Assert.That(AppArguments.Parse(["--theme", value]).Theme).IsEqualTo(expected);
    }

    [Test]
    public async Task Theme_without_a_valid_value_is_an_error()
    {
        await Assert.That(AppArguments.Parse(["--theme", "blue"]).Errors).Count().IsEqualTo(1);
        await Assert.That(AppArguments.Parse(["--theme"]).Errors).Count().IsEqualTo(1);
        await Assert.That(AppArguments.Parse(["--theme", "--gallery"]).Gallery).IsEqualTo(GalleryPage.Full);
    }

    [Test]
    public async Task Screenshot_with_gallery_and_theme()
    {
        var arguments = AppArguments.Parse(
            ["--gallery", "composite", "--theme", "light", "--screenshot", "docs/design/composite-light.png", "--full-height"]);

        await Assert.That(arguments.Gallery).IsEqualTo(GalleryPage.Composite);
        await Assert.That(arguments.Theme).IsEqualTo(ThemePreference.Light);
        await Assert.That(arguments.ScreenshotPath).IsEqualTo("docs/design/composite-light.png");
        await Assert.That(arguments.ScreenshotFullHeight).IsTrue();
        await Assert.That(arguments.Errors).IsEmpty();
    }

    [Test]
    public async Task Screenshot_without_a_file_is_an_error()
    {
        var arguments = AppArguments.Parse(["--screenshot"]);

        await Assert.That(arguments.ScreenshotPath).IsNull();
        await Assert.That(arguments.Errors).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Ignores_other_arguments()
    {
        var arguments = AppArguments.Parse(["--startup-probe", "probe.txt", "--gallery"]);

        await Assert.That(arguments.Gallery).IsEqualTo(GalleryPage.Full);
        await Assert.That(arguments.Errors).IsEmpty();
    }

    [Test]
    public async Task View_takes_a_page_name()
    {
        await Assert.That(AppArguments.Parse(["--view", "Settings"]).View).IsEqualTo("settings");
        await Assert.That(AppArguments.Parse(["--view"]).Errors).Count().IsEqualTo(1);
        await Assert.That(AppArguments.Parse(["--view", "--theme", "dark"]).Theme).IsEqualTo(ThemePreference.Dark);
    }

    [Test]
    public async Task The_view_error_names_the_registered_pages()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        var keys = shell.Registry.Pages.Select(p => p.Key).ToList();

        await Assert.That(AppArguments.Parse(["--view"], keys).Errors.Single())
            .IsEqualTo("--view: expected a page name (home, pullrequests, mergequeue, sprints, releases, pipelines, deployments, wiki, connect, settings or palette).");
    }

    [Test]
    public async Task Fixtures_take_a_folder()
    {
        await Assert.That(AppArguments.Parse(["--fixtures", "fixtures/default", "--view", "home"]).FixturesPath).IsEqualTo("fixtures/default");
        await Assert.That(AppArguments.Parse(["--fixtures"]).Errors).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Unregister_and_toast_activated_are_flags()
    {
        var plain = AppArguments.Parse([]);
        await Assert.That(plain.Unregister).IsFalse();
        await Assert.That(plain.ToastActivated).IsFalse();

        var unregister = AppArguments.Parse(["--unregister"]);
        await Assert.That(unregister.Unregister).IsTrue();
        await Assert.That(unregister.Errors).IsEmpty();

        // What COM starts the exe with when a toast is clicked and the app is not running.
        var activated = AppArguments.Parse(["-ToastActivated"]);
        await Assert.That(activated.ToastActivated).IsTrue();
        await Assert.That(activated.Unregister).IsFalse();
        await Assert.That(activated.Errors).IsEmpty();
    }
}
