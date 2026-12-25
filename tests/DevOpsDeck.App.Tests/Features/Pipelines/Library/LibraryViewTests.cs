using System.Net;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines.Library;

/// <summary>
/// The Pipelines page's Library view on the default fixtures: when it reads, the filter, the cursor and what is copied, that
/// nothing of a variable is stored or logged, and a person or a token that may not see it.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class LibraryViewTests
{
    private const string Path = "/_apis/distributedtask/variablegroups";

    private static MainWindowViewModel Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new MainWindowViewModel(builder.Registry, test.Services);
    }

    private static async Task<(MainWindowViewModel Shell, PipelinesViewModel Page)> OpenAsync(TestServices test)
    {
        var shell = Shell(test);
        shell.Start(PipelinesFeature.PageKey);
        await SettleAsync(shell, test);
        await Assert.That(shell.StartAction("view:library")).IsTrue();
        await SettleAsync(shell, test);
        return (shell, (PipelinesViewModel)shell.CurrentPage!);
    }

    private static async Task SettleAsync(MainWindowViewModel shell, TestServices test)
    {
        await test.Services.Sync.WhenSettledAsync();
        await shell.WhenIdleAsync();
    }

    private static int Reads(DefaultFixtures fixtures) => fixtures.Capture.Sent.Count(r => r.Uri.Contains(Path, StringComparison.Ordinal) && !r.Uri.Contains("actionFilter", StringComparison.Ordinal));

    private static string[] Names(PipelinesViewModel page) => [.. page.Library.VisibleRows.Select(r => r.Name)];

    private static void Press(PipelinesViewModel page, Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers = Avalonia.Input.KeyModifiers.None) =>
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, key, modifiers, PipelineKeyboard.MapFor(page) with { ViewCount = page.Views.Tabs.Count }), page, out _);

    [Test]
    public async Task The_groups_are_as_drawn_and_read_only_while_the_view_is_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Start(PipelinesFeature.PageKey);
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(0);

        var page = (PipelinesViewModel)shell.CurrentPage!;
        shell.StartAction("view:library");
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(1);
        await Assert.That(page.Library.VisibleRows.Select(r => $"{r.Name}: {r.MetaText}")).IsEquivalentTo(
            ["billing-secrets: Key Vault · 6", "orders-api Production: 11 · 2d", "orders-api Staging: 6 · 18h", "orders-api Test: 6 · 1h", "shared: other projects too · 4", "web Test: 7 · 3w"], CollectionOrdering.Matching);
        await Assert.That(page.SubjectName).IsEqualTo("billing-secrets");
        await Assert.That(page.Subject).IsNull();

        // F5, and after five minutes; not while another view or page is shown.
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(2);
        test.Time.Advance(TimeSpan.FromMinutes(6));
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(3);
        shell.StartAction("view:runs");
        test.Time.Advance(TimeSpan.FromHours(2));
        await SettleAsync(shell, test);
        shell.StartAction("view:library");
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(4);
        shell.NavigateTo("home");
        test.Time.Advance(TimeSpan.FromHours(2));
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(4);
        await Assert.That(test.Services.Settings.Current.PipelineRunOptions.View).IsEqualTo(PipelinesPageView.Library);
    }

    [Test]
    public async Task The_filter_finds_in_every_group_marks_it_and_puts_the_cursor_there()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        var detail = page.Library.Detail;

        shell.StartAction("filter:text=newcheckout");
        await Assert.That(Names(page)).IsEquivalentTo(["orders-api Production", "orders-api Staging", "orders-api Test", "web Test"], CollectionOrdering.Matching);
        await Assert.That(detail.Links.Items.Select(i => (LibraryVariableRow)i.Value).Where(v => v.IsFound).Select(v => v.Variable.Name)).IsEquivalentTo(["Feature.NewCheckout"]);
        await Assert.That(((LibraryVariableRow)detail.Links.Current!.Value).Variable.Name).IsEqualTo("Feature.NewCheckout");

        // A value; a secret by its name; the words for a secret find nothing.
        shell.StartAction("filter:text=orders-v3");
        await Assert.That(Names(page)).IsEquivalentTo(["orders-api Production"]);
        shell.StartAction("filter:text=ledger-pass");
        await Assert.That(Names(page)).IsEquivalentTo(["billing-secrets"]);
        shell.StartAction("filter:text=not shown");
        await Assert.That(Names(page)).IsEmpty();
        await Assert.That(page.Library.Entries.OfType<PipelineListNotice>().Single().Text).IsEqualTo("No variable group, variable or value matches \"not shown\".");
        await Assert.That(page.SubjectName).IsNull();

        // A group the filter hides is still found by name.
        await Assert.That(shell.StartAction("select-group:9")).IsTrue();
        await Assert.That((page.SubjectName, page.Library.Filter)).IsEqualTo(("web Test", string.Empty));
        await Assert.That(shell.StartAction("select-group:99")).IsFalse();
    }

    [Test]
    public async Task The_cursor_copies_a_value_and_never_a_secret()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        var detail = page.Library.Detail;

        // In the list Ctrl+C is the group's name; without a cursor the variable's lines say what to do.
        await Assert.That(page.StartAction("copy-id")).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["orders-api Test"]);
        await Assert.That(detail.CopyValueAction.UnavailableReason).IsEqualTo("Choose a variable first: click it, or j and k in the pane.");

        // Enter and Ctrl+C in the pane: the value under the cursor.
        page.Panes.Focus(Pane.Detail);
        detail.StartAction("select-variable:Log.Level");
        Press(page, Avalonia.Input.Key.Enter);
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("Information");
        await Assert.That(page.StartAction("copy-variable-name")).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("Log.Level");
        detail.StartAction("select-variable:Database.Name");
        await Assert.That(page.StartAction("copy-id")).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("orders-test");

        // The cursor stays on its variable through a refresh.
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(((LibraryVariableRow)detail.Links.Current!.Value).Variable.Name).IsEqualTo("Database.Name");

        // A secret: nothing is copied, and the footer says why.
        var before = test.Clipboard.Copied.Count;
        detail.StartAction("select-variable:Database.Password");
        Press(page, Avalonia.Input.Key.Enter);
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied.Count).IsEqualTo(before);
        await Assert.That(page.Panes.Notice).IsEqualTo("Azure DevOps does not show a secret's value.");

        await Assert.That(page.StartAction("copy-lines")).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied[^1].Split(Environment.NewLine).Length).IsEqualTo(5);
        await Assert.That(test.Clipboard.Copied[^1]).DoesNotContain("Password");

        await Assert.That(page.StartAction("open")).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/Sample%20Project/_library?itemType=VariableGroups&view=VariableGroupView&variableGroupId=18");
    }

    [Test]
    public async Task The_palette_finds_a_group_by_name_and_names_no_variable()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        page.Library.Detail.StartAction("select-variable:Feature.NewCheckout");
        page.Panes.Focus(Pane.Detail);

        var commands = shell.BuildCommands().ToList();

        await Assert.That(commands.Select(c => c.Title)).Contains("Variable group: web Test");
        await Assert.That(commands.Any(c => $"{c.Title} {c.Detail} {c.Keywords}".Contains("NewCheckout", StringComparison.OrdinalIgnoreCase))).IsFalse();
        commands.Single(c => c.Title == "Variable group: web Test").Run();
        await Assert.That(page.SubjectName).IsEqualTo("web Test");
    }

    [Test]
    public async Task Nothing_of_a_variable_is_on_disk_in_the_log_or_in_a_toast()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        page.Library.Detail.StartAction("select-variable:Api.BaseUrl");
        List<string> said = [];
        foreach (var action in LibraryActions.All.Where(a => a != LibraryActions.Edit))
        {
            await Assert.That(page.StartAction(action.Name)).IsTrue();
            await SettleAsync(shell, test);
            said.Add(test.Services.Actions.LastResult?.ToString() ?? string.Empty);
            said.Add(test.Services.Actions.LastResult?.Message ?? string.Empty);
        }

        fixtures.Capture.Status = (_, uri) => uri.Contains(Path, StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(page.Library.Error).IsNotNull();
        await Assert.That(page.Library.VisibleRows.Count).IsEqualTo(6);
        said.Add(page.Library.Error!);
        said.Add(test.ReadLog());
        foreach (var file in Directory.EnumerateFiles(test.DataDirectory, "*", SearchOption.AllDirectories))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            said.Add(await reader.ReadToEndAsync());
        }

        foreach (var secret in new[] { "Api.BaseUrl", "orders.test.example.com", "Database.Password", "Feature.NewCheckout", "billing-api-key", "orders-api Test" })
        {
            await Assert.That(said.Any(s => s.Contains(secret, StringComparison.OrdinalIgnoreCase))).IsFalse().Because(secret);
        }
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.Unauthorized)]
    public async Task A_refused_library_is_left_out_said_once_and_back_with_the_access(HttpStatusCode refusal)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains(Path, StringComparison.Ordinal) ? refusal : null;
        var (shell, _) = await OpenAsync(test);
        for (var i = 0; i < 3; i++)
        {
            shell.Refresh();
            await SettleAsync(shell, test);
        }

        var page = (PipelinesViewModel)shell.CurrentPage!;
        await Assert.That(page.Views.Tabs.Select(t => t.Name)).IsEquivalentTo(["Runs", "Pipelines"], CollectionOrdering.Matching);
        await Assert.That(page.IsRunsView).IsTrue();
        await Assert.That(shell.Panes.Notice).IsEqualTo(PipelinesViewModel.LibraryLeftOutNotice);
        await Assert.That(shell.BuildCommands().Select(c => c.Title)).DoesNotContain("Pipelines: show the library");
        await Assert.That(page.StartAction("view:library")).IsFalse();
        var asked = Reads(fixtures);
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(Reads(fixtures)).IsEqualTo(asked);

        // Asked again and still refused: no problem to tell. Then the access is there, and the view shown last with it.
        await test.Services.Access.CheckAsync();
        await Assert.That(test.Services.Access.Problem).IsNull();
        await Assert.That(test.Services.Access.Current.IsRefused(AccessArea.Library)).IsTrue();
        shell.NavigateTo("settings");
        fixtures.Capture.Status = null;
        await test.Services.Access.CheckAsync();
        shell.NavigateTo(PipelinesFeature.PageKey);
        await SettleAsync(shell, test);
        await Assert.That(shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(page.Views.Tabs.Count).IsEqualTo(3);
        await Assert.That(page.IsLibraryView).IsTrue();
        await Assert.That(page.Library.VisibleRows.Count).IsEqualTo(6);
    }

    [Test]
    public async Task A_token_that_is_not_accepted_leaves_nothing_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains(Path, StringComparison.Ordinal) || uri.Contains("connectionData", StringComparison.OrdinalIgnoreCase) ? HttpStatusCode.Unauthorized : null;
        var (shell, page) = await OpenAsync(test);
        shell.Refresh();
        await SettleAsync(shell, test);

        await Assert.That(shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(page.IsLibraryView).IsTrue();
        await Assert.That(test.Services.Access.Current.Areas).IsEmpty();
    }

    // Answers the library's next reads with the fixtures' groups as `change` leaves them.
    private static void Change(DefaultFixtures fixtures, Action<JsonArray> change) => fixtures.Capture.MapBody = (uri, text) =>
    {
        if (!uri.Contains(Path, StringComparison.Ordinal))
        {
            return text;
        }

        var answer = JsonNode.Parse(text)!;
        change(answer["value"]!.AsArray());
        return answer.ToJsonString();
    };

    private static JsonNode Of(JsonArray groups, int id) => groups.Single(g => (int)g!["id"]! == id)!;

    private static string? Cursor(PipelinesViewModel page) => (page.Library.Detail.Links.Current?.Value as LibraryVariableRow)?.Variable.Name;

    [Test]
    public async Task Copy_name_is_the_groups_name_wherever_the_keyboard_is()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        page.Panes.Focus(Pane.Detail);
        page.Library.Detail.StartAction("select-variable:Log.Level");

        shell.BuildCommands().Single(c => c.Title == "Variable group: copy name").Run();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["orders-api Test"]);

        // The row's right-click menu, which leaves the keyboard's pane as it is.
        ICopiedByName row = page.Library.VisibleRows.Single(r => r.Id == 18);
        await Assert.That(row.CopyHeader).IsEqualTo("Copy name");
        await Assert.That(page.StartAction(row.CopyAction)).IsTrue();
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["orders-api Test", "orders-api Test"]);

        // The key alone is the value, and the row says which was copied until the cursor leaves it.
        var variable = (LibraryVariableRow)page.Library.Detail.Links.Current!.Value;
        Press(page, Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Control);
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("Information");
        await Assert.That(variable.IsCopied).IsTrue();
        Press(page, Avalonia.Input.Key.K);
        await Assert.That(variable.IsCopied).IsFalse();
    }

    [Test]
    public async Task Shift_Enter_opens_the_group_and_copies_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        page.Panes.Focus(Pane.Detail);
        page.Library.Detail.StartAction("select-variable:Log.Level");

        Press(page, Avalonia.Input.Key.Enter, Avalonia.Input.KeyModifiers.Shift);
        await SettleAsync(shell, test);

        await Assert.That(test.Clipboard.Copied).IsEmpty();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("variableGroupId=18");
    }

    [Test]
    public async Task A_refresh_leaves_the_cursor_where_the_person_put_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        shell.StartAction("filter:text=database");
        await Assert.That(Cursor(page)).IsEqualTo("Database.Name");
        page.Panes.Focus(Pane.Detail);
        page.Library.Detail.StartAction("select-variable:Log.Level");
        var (links, moved) = (page.Library.Detail.Links, 0);
        var (items, variables) = (links.Items.ToList(), page.Library.Detail.Variables);
        links.PropertyChanged += (_, e) => moved += e.PropertyName == nameof(LinkCursor.Current) ? 1 : 0;

        // Read again as it was: the same lines, and nothing moves (the view scrolls to the cursor when Current changes).
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That((Cursor(page), moved)).IsEqualTo(("Log.Level", 0));
        await Assert.That(links.Items.Zip(items).All(pair => ReferenceEquals(pair.First, pair.Second))).IsTrue();
        await Assert.That(page.Library.Detail.Variables).IsSameReferenceAs(variables);

        // Another value, a variable more and one less: the rest stays the same lines.
        Change(fixtures, groups =>
        {
            var changed = Of(groups, 18)["variables"]!.AsObject();
            changed["Log.Level"]!["value"] = "Trace";
            changed["Added"] = new JsonObject { ["value"] = "1" };
            changed.Remove("Database.Name");
        });
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That((Cursor(page), moved)).IsEqualTo(("Log.Level", 0));
        await Assert.That(links.Items.Except(items).Select(i => ((LibraryVariableRow)i.Value).Variable.Name)).IsEquivalentTo(["Added"]);
        Press(page, Avalonia.Input.Key.Enter);
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["Trace"]);

        // The variable itself is gone: the cursor is on none, never on another.
        Change(fixtures, groups => Of(groups, 18)["variables"]!.AsObject().Remove("Log.Level"));
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(Cursor(page)).IsNull();
        Press(page, Avalonia.Input.Key.Enter);
        await SettleAsync(shell, test);
        await Assert.That(test.Clipboard.Copied.Count).IsEqualTo(1);

        // Another filter does move it.
        shell.StartAction("filter:text=orders.test");
        await Assert.That(Cursor(page)).IsEqualTo("Api.BaseUrl");
    }

    [Test]
    public async Task A_group_the_person_chose_stays_when_a_refresh_takes_it_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        shell.StartAction("select-group:18");
        page.Panes.Focus(Pane.Detail);
        page.Library.Detail.StartAction("select-variable:Log.Level");
        string Heading() => page.Library.Entries.OfType<LibraryHeading>().Single().Count;

        // Deleted: in its place, with a reason, not counted, and its pane as it was.
        Change(fixtures, groups => groups.Remove(Of(groups, 18)));
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That(Names(page)).IsEquivalentTo(["billing-secrets", "orders-api Production", "orders-api Staging", "orders-api Test", "shared", "web Test"], CollectionOrdering.Matching);
        var kept = page.Library.VisibleRows.Single(r => r.Id == 18);
        await Assert.That((kept.KeptReason, page.SubjectName, Cursor(page), Heading())).IsEqualTo(("No longer in this list", "orders-api Test", "Log.Level", "5"));
        await Assert.That(shell.BuildCommands().Select(c => c.Title)).DoesNotContain("Variable group: orders-api Test");

        // Read again it stays; back in the list it is an ordinary row again.
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That((kept.IsKept, page.SubjectName)).IsEqualTo((true, "orders-api Test"));
        fixtures.Capture.MapBody = null;
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That((kept.IsKept, page.SubjectName, Cursor(page), Heading())).IsEqualTo((false, "orders-api Test", "Log.Level", "6"));

        // The filter finds it no more: kept too, until another group is chosen.
        shell.StartAction("filter:text=information");
        await Assert.That(Names(page)).Contains("orders-api Test");
        Change(fixtures, groups => Of(groups, 18)["variables"]!["Log.Level"]!["value"] = "Trace");
        shell.Refresh();
        await SettleAsync(shell, test);
        await Assert.That((kept.IsKept, page.SubjectName)).IsEqualTo((true, "orders-api Test"));
        page.Library.Filter = string.Empty;
        await Assert.That((kept.IsKept, page.SubjectName, page.Library.VisibleRows.Count)).IsEqualTo((false, "orders-api Test", 6));

        Change(fixtures, groups => groups.Remove(Of(groups, 18)));
        shell.Refresh();
        await SettleAsync(shell, test);
        page.MoveSelection(1);
        await Assert.That((page.SubjectName, page.Library.VisibleRows.Count, page.Library.Entries.OfType<LibraryRowViewModel>().Count())).IsEqualTo(("shared", 5, 5));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_group_selected_by_itself_stays_only_for_someone_in_its_pane(bool isInPane)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = await OpenAsync(test);
        if (isInPane)
        {
            page.Panes.Focus(Pane.Detail);
        }

        Change(fixtures, groups => groups.Remove(groups.Single(g => (string)g!["name"]! == "billing-secrets")));
        shell.Refresh();
        await SettleAsync(shell, test);

        await Assert.That(page.SubjectName).IsEqualTo(isInPane ? "billing-secrets" : "orders-api Production");
    }

    [Test]
    public async Task A_refusal_known_only_when_the_person_went_on_takes_the_tab_and_nothing_else()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Start(PipelinesFeature.PageKey);
        await SettleAsync(shell, test);
        var page = (PipelinesViewModel)shell.CurrentPage!;

        // The 401 says nothing yet: who the token belongs to is asked, and answered only when the person reads a run.
        fixtures.Capture.Status = (_, uri) => uri.Contains(Path, StringComparison.Ordinal) ? HttpStatusCode.Unauthorized : null;
        var asked = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("connectionData", StringComparison.OrdinalIgnoreCase))
            {
                return Task.CompletedTask;
            }

            asked.TrySetResult();
            return answer.Task;
        };
        shell.StartAction("view:library");
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        shell.StartAction("view:runs");
        page.MoveSelection(1);
        page.Panes.Focus(Pane.Detail);
        await page.WhenLoadedAsync();
        page.Links!.Move(1);
        var (run, link) = (page.SubjectName, ((LinkCursor)page.Links).Current);
        await Assert.That(link).IsNotNull();

        answer.SetResult();
        await SettleAsync(shell, test);
        await Wait.UntilAsync(() => page.Views.Tabs.Count == 2);

        await Assert.That(shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That((page.SubjectName, page.Panes.Focused)).IsEqualTo((run, Pane.Detail));
        await Assert.That(((LinkCursor)page.Links!).Current).IsSameReferenceAs(link);
        await Assert.That(page.Library.Groups).IsEmpty();

        // Allowed again: the tab is back, and the person is not moved.
        fixtures.Capture.Status = null;
        await test.Services.Access.CheckAsync();
        await SettleAsync(shell, test);
        await Assert.That(page.Views.Tabs.Select(t => (t.Name, t.IsSelected))).IsEquivalentTo([("Runs", true), ("Pipelines", false), ("Library", false)], CollectionOrdering.Matching);
        await Assert.That(page.SubjectName).IsEqualTo(run);
    }
}
