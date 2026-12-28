using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>What the palette does with several projects: every number and command says, and means, one project.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectPaletteTests
{
    [Test]
    [Arguments("#4101", "/_apis/wit/")]
    [Arguments("!4821", "/pullrequests/4821")]
    [Arguments("run 9120", "/_apis/build/")]
    public async Task A_typed_number_is_the_shown_projects_though_the_first_has_the_same(string text, string address)
    {
        using var app = new CopiedProjects();
        app.Shell.Start("deployments");
        await app.SettleAsync();
        foreach (var (key, number) in new[] { (3, 2), (2, 1) })
        {
            await Assert.That(app.Page.ChooseProject(key)).IsTrue();
            await app.OpenAsync("deployments", number);
            var project = app.Projects[number - 1];
            var before = app.Sent.Count;

            var items = Items(app);
            var row = items.Recognise(text)[0];
            var found = await items.PeekAsync(row, CancellationToken.None);
            row.Show(found);

            await Assert.That(row.Project).IsEqualTo(project.Project);
            await Assert.That(row.ToolTip).Contains(project.Project);

            // The title needs the room of the browser's key, which the tooltip has.
            await Assert.That(row.ShowsBrowserHint).IsFalse();
            await Assert.That(row.ToolTip).EndsWith("Shift+Enter browser");
            await Assert.That(row.Ref!.Value.Project).IsEqualTo(project.ItemProject);
            await Assert.That(app.Sent.Skip(before).Where(s => s.Uri.Contains(address, StringComparison.Ordinal) && s.Project != 0).Select(s => s.Project).Distinct().Where(p => p != number)).IsEmpty();
            await Assert.That(items.Open(row, inBrowser: false)).IsTrue();
            await Assert.That(app.Shell.SidePane.Tabs[^1].Tab.Connection).IsSameReferenceAs(project);
            await app.SettleAsync();
        }
    }

    [Test]
    public async Task A_number_of_another_project_opens_with_that_projects_connection()
    {
        // The second is the default fixtures' own project here, the first another one that has neither.
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var shell = Shell(test);
        two.SecondCapture.Status = (_, uri) => uri.Contains("pullrequests/4821", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        shell.Start("sprints");
        var items = shell.Palette.Lookup!;
        foreach (var text in new[] { "#4101", "!4821" })
        {
            var row = items.Recognise(text)[0];
            await Assert.That(row.Ref!.Value.Project).IsNull().Because(text);
            row.Show(await items.PeekAsync(row, CancellationToken.None));

            await Assert.That(row.Project).IsEqualTo("Sample Project").Because(text);
            await Assert.That(items.Open(row, inBrowser: false)).IsTrue();
            await Assert.That(shell.SidePane.Tabs[^1].Tab.Connection!.Project).IsEqualTo("Sample Project").Because(text);
        }

        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task Enter_on_a_typed_number_waits_for_its_read_which_tells_the_project()
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var shell = Shell(test);
        two.SecondCapture.Status = (_, uri) => uri.Contains("pullrequests/4821", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        shell.Start("sprints");
        await shell.WhenIdleAsync();
        var palette = shell.Palette;

        // What is pressed before the answer opens nothing once the text is another, the selection moved or the palette is closed.
        foreach (var (how, leave) in new (string, Action)[]
        {
            ("another text", () => palette.Filter = "sprints"),
            ("another row", () => palette.MoveSelection(1)),
            ("closed", palette.Close),
        })
        {
            var held = await EnterAsync();
            leave();
            held.SetResult();
            await palette.ResultsLoaded;
            await shell.WhenIdleAsync();
            await Assert.That(shell.SidePane.Tabs.Count).IsEqualTo(0).Because(how);
            await Assert.That(palette.IsOpen).IsEqualTo(how != "closed").Because(how);
        }

        var answer = await EnterAsync();
        answer.SetResult();
        await palette.ResultsLoaded;
        await Assert.That(palette.IsOpen).IsFalse();
        await Assert.That(shell.SidePane.Tabs.Single().Tab.Connection!.Project).IsEqualTo("Sample Project");
        await shell.WhenIdleAsync();

        // Enter, its read on its way and not answered.
        async Task<TaskCompletionSource> EnterAsync()
        {
            var hold = new TaskCompletionSource();
            var asked = new TaskCompletionSource();
            two.SecondCapture.Hold = uri =>
            {
                if (!uri.Contains("pullrequests/4821", StringComparison.Ordinal))
                {
                    return Task.CompletedTask;
                }

                asked.TrySetResult();
                return hold.Task;
            };
            shell.OpenPalette();
            palette.Filter = "!4821";
            test.Time.Advance(PaletteItems.Debounce);
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
            palette.RunSelected();
            await Assert.That((palette.IsOpen, palette.Results.Single().Note)).IsEqualTo((true, "Opens once it is read"));
            await Assert.That(shell.SidePane.Tabs.Count).IsEqualTo(0);
            return hold;
        }
    }

    [Test]
    public async Task Enter_waits_for_nothing_with_one_project_or_an_address()
    {
        foreach (var (count, text) in new[] { (1, "!4821"), (2, "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821") })
        {
            using var app = new CopiedProjects(count);
            app.Shell.Start("sprints");
            await app.SettleAsync();
            app.Shell.OpenPalette();
            app.Shell.Palette.Filter = text;
            app.Shell.Palette.RunSelected();
            await Assert.That(app.Shell.Palette.IsOpen).IsFalse().Because(text);
            await Assert.That(app.Shell.SidePane.Tabs.Count).IsEqualTo(1).Because(text);
            await app.SettleAsync();
        }
    }

    [Test]
    public async Task A_number_found_in_another_project_does_not_stand_among_the_recent_ones_too()
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var shell = Shell(test);
        two.SecondCapture.Status = (_, uri) => uri.Contains("pullrequests/4821", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        shell.Start("sprints");
        var item = test.Services.Connection.Projects[1].Item("pullrequest", "4821");
        shell.OpenBeside(item);
        await shell.WhenIdleAsync();

        shell.SidePane.CloseActive();
        shell.OpenPalette();
        shell.Palette.Filter = "!4821";
        await Assert.That(Recent()).IsEqualTo(1);
        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;

        await Assert.That(shell.Palette.Results.Single().Ref).IsEqualTo(item);
        await Assert.That(Recent()).IsEqualTo(0);
        await Assert.That(shell.Palette.Items.Any(c => c.Item == item)).IsFalse();
        await Assert.That(shell.Palette.Current).IsSameReferenceAs(shell.Palette.Results[0]);

        // No heading is left without a row.
        var rows = shell.Palette.Rows;
        await Assert.That(rows.Where((r, i) => r is PaletteHeading && (i + 1 == rows.Count || rows[i + 1] is PaletteHeading))).IsEmpty();

        int Recent() => shell.Palette.Rows.OfType<PaletteEntry>().Count(e => e.Command.Item == item);
    }

    [Test]
    public async Task With_one_project_a_row_names_none()
    {
        using var app = new CopiedProjects(1);
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var items = Items(app);
        var row = items.Recognise("!4821").Single();
        row.Show(await items.PeekAsync(row, CancellationToken.None));
        await Assert.That((row.Project, row.Ref!.Value.Project)).IsEqualTo((null, null));
        await Assert.That(app.Shell.BuildCommands().Count(c => c.Title == "New tag…")).IsEqualTo(1);
    }

    [Test]
    public async Task Commands_that_mean_one_project_name_it_the_shown_one_first()
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("deployments");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        var commands = app.Shell.BuildCommands().ToList();
        await Assert.That(commands.Where(c => c.Title.StartsWith("New tag", StringComparison.Ordinal)).Select(c => c.Title))
            .IsEquivalentTo(["New tag in Copy 2…", "New tag in Sample Project…", "New tag in Copy 3…"], CollectionOrdering.Matching);
        foreach (var title in new[] { SettingsFeature.DeploymentsCommandTitle, SettingsFeature.ExportCommandTitle })
        {
            await Assert.That(commands.Single(c => c.Title == title).Detail).IsEqualTo("Copy 2").Because(title);
        }

        // Its tab has a choice of project of its own.
        await Assert.That(commands.Single(c => c.Title == SettingsFeature.ProfileCommandTitle).Detail).IsNull();

        // It clears what is stored of all of them.
        var clear = ClearCache.Create(app.Test.Services.Connection, app.Projects[0], app.Test.Services.Avatars);
        await Assert.That(clear.Subject).IsEqualTo("fabrikam-sample · Sample Project, Copy 2 and Copy 3");
        await Assert.That(clear.Details).Contains("stored lists of fabrikam-sample · Sample Project, Copy 2 and Copy 3");
        await app.SettleAsync();
    }

    private static PaletteItems Items(CopiedProjects app) => app.Shell.Palette.Lookup!;

    private static MainWindowViewModel Shell(TestServices test)
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new MainWindowViewModel(builder.Registry, test.Services);
    }
}
