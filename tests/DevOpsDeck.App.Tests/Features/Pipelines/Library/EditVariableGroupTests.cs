using System.Net;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines.Library;

/// <summary>
/// Edit on a variable group over the default fixtures: what is sent, that it is sent once, somebody else's change, a refusal, a
/// lost answer, and that nothing of it is said, logged or stored. Group 21 has no secret, 4 is in two projects and is changed by
/// somebody else after its first read, 18 has a secret, 17 may not be changed, 12 is a Key Vault's.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class EditVariableGroupTests
{
    private const string Groups = "/_apis/distributedtask/variablegroups/";

    private sealed class Editing(DefaultFixtures fixtures, TestServices test, MainWindowViewModel shell) : IDisposable
    {
        public DefaultFixtures Fixtures => fixtures;

        public TestServices Test => test;

        public ActionPipeline Actions => test.Services.Actions;

        public PipelinesViewModel Page => (PipelinesViewModel)shell.CurrentPage!;

        public EditGroupForm Form => (EditGroupForm)Actions.Pending!.Form!;

        public string[] Puts => [.. fixtures.Capture.Bodies.Where(b => b.Method == "PUT").Select(b => b.Body)];

        public static async Task<Editing> OpenAsync(int id, Action<DefaultFixtures>? before = null)
        {
            var fixtures = new DefaultFixtures();
            before?.Invoke(fixtures);
            var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            var editing = new Editing(fixtures, test, new MainWindowViewModel(builder.Registry, test.Services));
            editing.Shell.Start(PipelinesFeature.PageKey);
            await editing.SettleAsync();
            editing.Shell.StartAction("view:library");
            await editing.SettleAsync();
            editing.Shell.StartAction($"select-group:{id}");
            return editing;
        }

        private MainWindowViewModel Shell => shell;

        public async Task SettleAsync()
        {
            await test.Services.Sync.WhenSettledAsync();
            await shell.WhenIdleAsync();
        }

        public async Task EditAsync(params string[] fills)
        {
            await Assert.That(Page.StartAction("edit")).IsTrue();
            await test.Services.DialogOpening;
            Fill(fills);
        }

        public void Fill(params string[] fills)
        {
            foreach (var fill in fills)
            {
                if (!Form.Fill(fill))
                {
                    throw new InvalidOperationException($"{fill} did nothing: {Form.Problem}");
                }
            }
        }

        /// <summary>Presses Save and waits until it is answered: the dialog is closed, or open again.</summary>
        public async Task SaveAsync()
        {
            var wasSending = false;
            void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                wasSending |= Actions.IsSending;
                if (e.PropertyName == nameof(ActionPipeline.LastResult) && Actions.LastResult is { } result)
                {
                    Said.Add($"{result} {result.Message}");
                }
            }

            Actions.PropertyChanged += Watch;
            Actions.Confirm();
            await Wait.UntilAsync(() => wasSending && !Actions.IsSending && (Actions.Pending is not null || Actions.LastRun.IsCompleted));
            Actions.PropertyChanged -= Watch;
            await SettleAsync();
        }

        /// <summary>Every notice a save gave, also one the dialog took the place of when it opened again.</summary>
        public List<string> Said { get; } = [];

        public async Task CloseAsync()
        {
            Actions.Cancel();
            await Actions.LastRun;
            await SettleAsync();
        }

        public void Dispose()
        {
            test.Dispose();
            fixtures.Dispose();
        }
    }

    private static Task<Editing> OpenAsync(int id, Action<DefaultFixtures>? before = null) => Editing.OpenAsync(id, before);

    private static bool IsOne(string uri, int id) => uri.Contains($"{Groups}{id}?", StringComparison.Ordinal);

    [Test]
    public async Task A_save_reads_the_group_again_and_sends_it_once_with_only_the_changes()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Api.TimeoutSeconds=60", "add:Cache.Minutes=15");
        await Assert.That(edit.Actions.PendingTitle).IsEqualTo("Edit orders-api Staging");
        await Assert.That(edit.Form.Edits.Count).IsEqualTo(2);
        edit.Fill("review");
        await Assert.That(edit.Actions.PendingTitle).IsEqualTo("Change orders-api Staging?");
        await Assert.That(string.Join('|', edit.Form.ReviewRows.Select(r => r.InWords))).IsEqualTo("Changed: Api.TimeoutSeconds: 30 → 60|New: Cache.Minutes: 15");
        await Assert.That(edit.Form.KeptText).IsEqualTo("5 variables");
        var before = edit.Fixtures.Capture.Sent.Count;

        await edit.SaveAsync();

        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "library", "group-21.json")))!;
        expected["variables"]!["Api.TimeoutSeconds"]!["value"] = "60";
        expected["variables"]!["Cache.Minutes"] = new JsonObject { ["value"] = "15" };
        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(edit.Puts.Single()), expected)).IsTrue();
        var sent = edit.Fixtures.Capture.Sent.Skip(before).Select(s => s.Method).Take(2);
        await Assert.That(string.Join(' ', sent)).IsEqualTo("GET PUT");
        await Assert.That(edit.Actions.LastResult!.Message).IsEqualTo("Saved the variable group.");
        await Assert.That(edit.Actions.Pending).IsNull();
        await Assert.That(edit.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Opening_and_reviewing_change_nothing_and_a_value_with_line_breaks_stays()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync();
        await Assert.That(edit.Form.Problem).IsEqualTo("Nothing is changed yet.");
        var banner = edit.Form.Rows.Single(r => r.Name == "Startup.Banner");
        await Assert.That((banner.Value, banner.HasLines, banner.Note, banner.LineBreak)).IsEqualTo(("Orders API\n  staging ", true, "It has 1 space at the end and 2 lines.", "\n"));
        edit.Fill("set:Log.Level=Debug", "undo:Log.Level");
        await Assert.That(edit.Form.Edits.Count).IsEqualTo(0);
        await Assert.That(edit.Puts).IsEmpty();
    }

    [Test]
    [Arguments("add:log.level=x", "names must differ by more than case.")]
    [Arguments("add: =x", "Give the variable a name.")]
    [Arguments("add: a=x", "starts or ends with a space")]
    [Arguments("rename:Log.Level=Database.Name", "There is another variable called")]
    [Arguments("group-name: ", "Give the group a name.")]
    public async Task A_name_that_cannot_be_is_said_before_the_review(string fill, string problem)
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync(fill);
        await Assert.That(edit.Form.Problem).Contains(problem);
        await Assert.That(edit.Form.Fill("review")).IsFalse();
    }

    [Test]
    public async Task Somebody_elses_change_stops_the_save_and_only_mine_goes_on_top()
    {
        using var edit = await OpenAsync(4);
        await edit.EditAsync("set:Notify.Channel=alerts", "set:Region=south", "review");
        await Assert.That(edit.Form.ReviewConsequence).Contains("Web Shop").And.Contains("cannot be undone").And.Contains("may not get them");
        await edit.SaveAsync();

        await Assert.That(edit.Puts).IsEmpty();
        await Assert.That(edit.Actions.PendingTitle).IsEqualTo("Somebody else changed it");
        await Assert.That(edit.Actions.PendingConsequence).StartsWith("shared was changed by Robin Sample at ").And.EndsWith("while you were editing. Nothing was saved.");
        await Assert.That(edit.Said.Single()).Contains("Nothing was saved: somebody else changed the variable group.");
        await Assert.That(edit.Form.TheirChanges.Single().InWords).IsEqualTo("Changed: Region: north → west");
        await Assert.That(edit.Form.MineText).IsEqualTo("2 changes, still here");
        await Assert.That(edit.Actions.ConfirmCommand.CanExecute(null)).IsFalse();

        edit.Fill("use-mine");
        await Assert.That(edit.Actions.PendingConfirmText).IsEqualTo("Put mine on top of theirs");
        edit.Actions.Confirm();
        await Assert.That(edit.Form.IsReviewing).IsTrue();
        await Assert.That(string.Join('|', edit.Form.ReviewRows.Select(r => r.InWords))).IsEqualTo("Changed: Notify.Channel: releases → alerts|Changed: Region: west → south");
        await edit.SaveAsync();

        var sent = JsonNode.Parse(edit.Puts.Single())!;
        await Assert.That(((string?)sent["variables"]!["Region"]!["value"], (string?)sent["modifiedOn"], sent["variableGroupProjectReferences"]!.AsArray().Count)).IsEqualTo(("south", "2026-12-14T08:11:00Z", 2));
        await Assert.That(edit.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task Theirs_for_everything_leaves_nothing_to_save()
    {
        using var edit = await OpenAsync(4);
        await edit.EditAsync("set:Region=south", "review");
        await edit.SaveAsync();
        edit.Fill("use-theirs");
        edit.Actions.Confirm();
        await Assert.That((edit.Form.IsReviewing, edit.Form.IsEditing, edit.Form.Edits.Count)).IsEqualTo((false, true, 0));
        await Assert.That(edit.Form.Rows.Single(r => r.Name == "Region").Value).IsEqualTo("west");
        await Assert.That(edit.Puts).IsEmpty();
    }

    [Test]
    public async Task A_refusal_says_what_it_needs_and_a_typed_secret_is_gone()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Refused", "add-secret:Api.Key", "review");
        await Assert.That(edit.Actions.PendingConsequence).EndsWith("changed only in the browser.");
        await Assert.That(edit.Actions.PendingDetails).DoesNotContain("invented").And.Contains("***");
        await Assert.That(edit.Form.ReviewRows.Any(r => r.InWords.Contains("invented", StringComparison.Ordinal))).IsFalse();
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Single()).Contains("invented");
        await Assert.That(edit.Actions.PendingWarning).Contains("Read, create & manage");
        await Assert.That(edit.Said.Single()).Contains("Azure DevOps refused to save the variable group.");
        var row = edit.Form.Rows.Single(r => r.Name == "Api.Key");
        await Assert.That((row.Value, row.IsValueGone, edit.Form.IsReviewing)).IsEqualTo((string.Empty, true, false));
        await Assert.That(edit.Form.Problem).StartsWith("Type the value again");
    }

    [Test]
    public async Task A_lost_answer_is_looked_up_and_never_sent_again_by_itself()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=No answer", "review");
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingWarning).Contains("your changes are not there yet").And.Contains("may still arrive");
        await Assert.That(edit.Form.Edits.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_lost_answer_whose_change_is_there_is_saved()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=No answer", "review");
        var saved = false;
        edit.Fixtures.Capture.NoAnswer = (method, _) => method == "PUT" && (saved = true);
        edit.Fixtures.Capture.MapBody = (uri, text) => saved && IsOne(uri, 21) ? text.Replace("\"Information\"", "\"No answer\"", StringComparison.Ordinal) : text;
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.Pending).IsNull();
        await Assert.That(edit.Actions.LastResult!.Message).IsEqualTo("Saved the variable group. Azure DevOps did not answer, but your changes are there.");
    }

    [Test]
    public async Task A_secret_that_is_there_after_a_lost_answer_is_not_said_to_have_my_value()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("add-secret:Api.Key");
        edit.Form.Rows.Single(r => r.Name == "Api.Key").Value = "  invented ";
        await Assert.That(edit.Form.Rows.Single(r => r.Name == "Api.Key").Note!).EndsWith("It has spaces at the start and spaces at the end.");
        edit.Fill("review");
        var saved = false;
        edit.Fixtures.Capture.NoAnswer = (method, _) => method == "PUT" && (saved = true);
        edit.Fixtures.Capture.MapBody = (uri, text) =>
        {
            if (!saved || !IsOne(uri, 21))
            {
                return text;
            }

            var group = JsonNode.Parse(text)!;
            group["variables"]!["Api.Key"] = new JsonObject { ["value"] = null, ["isSecret"] = true };
            return group.ToJsonString();
        };
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.LastResult!.Message).EndsWith("your changes are there. A secret of that name is there; whether it has your value cannot be read.");
    }

    [Test]
    public async Task A_lost_answer_that_cannot_be_looked_up_may_have_been_saved()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Debug", "review");
        var sent = false;
        edit.Fixtures.Capture.NoAnswer = (method, uri) => (sent |= method == "PUT") && uri.Contains(Groups, StringComparison.Ordinal);
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingWarning).Contains("may have been saved");
    }

    // A save whose answer and whose look after it were both lost, though it arrived when `arrives`.
    private static async Task<Editing> LostAsync(bool arrives, params string[] fills)
    {
        var edit = await OpenAsync(21);
        await edit.EditAsync([.. fills, "review"]);
        var sent = false;
        edit.Fixtures.Capture.NoAnswer = (method, uri) => (sent |= method == "PUT") && uri.Contains(Groups, StringComparison.Ordinal);
        await edit.SaveAsync();
        edit.Fixtures.Capture.NoAnswer = null;
        if (arrives)
        {
            var there = JsonNode.Parse(edit.Puts.Single())!;
            there["modifiedOn"] = "2026-12-14T09:00:00Z";
            foreach (var (_, variable) in there["variables"]!.AsObject().Where(v => v.Value!["isSecret"] is not null))
            {
                variable!["value"] = null;
            }

            edit.Fixtures.Capture.MapBody = (uri, text) => IsOne(uri, 21) && uri.Contains("/_apis", StringComparison.Ordinal) ? there.ToJsonString() : text;
        }

        return edit;
    }

    [Test]
    public async Task A_save_that_arrived_unseen_is_mine_and_not_sent_again()
    {
        using var edit = await LostAsync(arrives: true, "set:Log.Level=Debug");
        await Assert.That(edit.Form.IsReviewing).IsTrue();
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.Pending).IsNull();
        await Assert.That(edit.Actions.LastResult!.Succeeded).IsTrue();
        await Assert.That(edit.Actions.LastResult.Message).Contains("your changes are there; nothing was sent again.");
    }

    [Test]
    public async Task A_save_with_a_new_secret_that_arrived_unseen_is_no_group_with_secrets_of_somebody_else()
    {
        using var edit = await LostAsync(arrives: true, "add-secret:Api.Key");
        edit.Form.Rows.Single(r => r.Name == "Api.Key").Value = "invented-again";
        edit.Fill("review");
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.Pending).IsNull();
        await Assert.That(edit.Actions.LastResult!.Message).EndsWith("A secret of that name is there; whether it has your value cannot be read.");
    }

    [Test]
    public async Task What_was_changed_after_a_save_that_arrived_unseen_is_looked_at_first()
    {
        using var edit = await LostAsync(arrives: true, "set:Log.Level=Debug");
        edit.Fill("back", "set:Log.Level=Trace", "set:Api.TimeoutSeconds=60");
        await Assert.That(edit.Actions.PendingWarning).Contains("may have been saved");
        edit.Fill("review");
        await Assert.That(edit.Actions.PendingWarning).Contains("did not answer the last save");
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That((edit.Form.IsEditing, edit.Form.HasConflict)).IsEqualTo((true, false));
        await Assert.That(edit.Actions.PendingWarning).StartsWith("The save that Azure DevOps did not answer had arrived.");
        edit.Fill("review");
        await Assert.That(string.Join('|', edit.Form.ReviewRows.Select(r => r.InWords).Order(StringComparer.Ordinal))).IsEqualTo("Changed: Api.TimeoutSeconds: 30 → 60|Changed: Log.Level: Debug → Trace");
    }

    [Test]
    [Arguments("set:Log.Level=Debug", "undo:Log.Level;set:Api.TimeoutSeconds=60", "Changed: Api.TimeoutSeconds: 30 → 60|Changed: Log.Level: Debug → Information")]
    [Arguments("remove:Log.Level", "undo:Log.Level;set:Api.TimeoutSeconds=60", "Changed: Api.TimeoutSeconds: 30 → 60|New: Log.Level: Information")]
    [Arguments("add:Extra=1", "remove:Extra;set:Api.TimeoutSeconds=60", "Changed: Api.TimeoutSeconds: 30 → 60|Removed: Extra, was 1")]
    [Arguments("rename:Log.Level=Level.Y", "rename:Level.Y=Level.Z", "Renamed: Level.Y: Level.Y → Level.Z")]
    [Arguments("set:Log.Level=Debug", "undo:Log.Level", "Changed: Log.Level: Debug → Information")]
    [Arguments("group-name:other", "group-name:orders-api Staging", "Renamed: Name of the group: other → orders-api Staging")]
    public async Task What_was_undone_after_a_save_that_arrived_unseen_is_an_edit_back(string sent, string then, string review)
    {
        using var edit = await LostAsync(arrives: true, sent);
        edit.Fill(["back", .. then.Split(';'), "review"]);
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingWarning).Contains("also what you undid").And.DoesNotContain("cannot be carried over");
        edit.Fill("review");
        await Assert.That(string.Join('|', edit.Form.ReviewRows.Select(r => r.InWords).Order(StringComparer.Ordinal))).IsEqualTo(review);
    }

    [Test]
    public async Task What_was_undone_after_a_save_that_did_not_arrive_sends_nothing()
    {
        using var edit = await LostAsync(arrives: false, "set:Log.Level=Debug");
        edit.Fill("back", "undo:Log.Level", "review");
        await Assert.That(edit.Form.ReviewConsequence).StartsWith("You want the group as it was");
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingWarning).Contains("nothing was sent").And.Contains("may still arrive");
    }

    [Test]
    public async Task What_was_undone_is_asked_when_somebody_changed_the_group_after_the_save_that_arrived()
    {
        using var edit = await LostAsync(arrives: true, "set:Log.Level=Debug");
        var arrived = edit.Fixtures.Capture.MapBody!;
        edit.Fixtures.Capture.MapBody = (uri, text) => arrived(uri, text).Replace("\"true\"", "\"false\"", StringComparison.Ordinal);
        edit.Fill("back", "undo:Log.Level", "set:Api.TimeoutSeconds=60", "review");
        await edit.SaveAsync();

        await Assert.That(edit.Form.Clashes.Select(c => $"{c.Clash.Title}: {c.Clash.Theirs} / {c.Clash.Mine}")).IsEquivalentTo(["Log.Level: Debug / Information"]);
        edit.Fill("use-mine");
        edit.Actions.Confirm();
        await Assert.That(string.Join('|', edit.Form.ReviewRows.Select(r => r.InWords).Order(StringComparer.Ordinal))).IsEqualTo("Changed: Api.TimeoutSeconds: 30 → 60|Changed: Log.Level: Debug → Information");
    }

    [Test]
    public async Task What_is_left_after_a_save_with_a_secret_that_arrived_unseen_is_listed_for_the_browser()
    {
        using var edit = await LostAsync(arrives: true, "set:Log.Level=Debug", "add-secret:Api.Key");
        edit.Form.Rows.Single(r => r.Name == "Api.Key").Value = "invented-again";
        edit.Fill("undo:Log.Level", "review");
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Form.LeftTitle).IsEqualTo("Still to change, in the browser");
        await Assert.That(string.Join('|', edit.Form.LeftRows.Select(r => r.InWords))).IsEqualTo("Changed: Log.Level: Debug → Information|Changed: Api.Key: a secret → a new value, not shown");
        await Assert.That(edit.Form.IsShowingLeft).IsTrue();
    }

    [Test]
    public async Task A_change_after_a_save_without_an_answer_is_not_called_somebody_elses_alone()
    {
        using var edit = await LostAsync(arrives: false, "set:Log.Level=Debug");
        edit.Fixtures.Capture.MapBody = (uri, text) => IsOne(uri, 21) ? text.Replace("\"true\"", "\"false\"", StringComparison.Ordinal) : text;
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingConsequence).StartsWith("Azure DevOps did not answer").And.DoesNotContain("Nothing was saved");
        await Assert.That(edit.Said[^1]).Contains("the save that was not answered may be among it");
    }

    [Test]
    public async Task A_throttled_save_is_refused_and_the_next_one_reads_again()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Debug", "review");
        edit.Fixtures.Capture.Status = (method, _) => method == "PUT" ? HttpStatusCode.TooManyRequests : null;
        await edit.SaveAsync();
        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Actions.PendingWarning).Contains("nothing was saved");

        edit.Fixtures.Capture.Status = null;
        var before = edit.Fixtures.Capture.Sent.Count;
        await edit.SaveAsync();
        await Assert.That(string.Join(' ', edit.Fixtures.Capture.Sent.Skip(before).Select(s => s.Method).Take(2))).IsEqualTo("GET PUT");
        await Assert.That(edit.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task A_shared_group_whose_other_project_is_left_out_is_edited_in_the_browser()
    {
        using var edit = await OpenAsync(4, f => f.Capture.MapBody = (uri, text) =>
        {
            if (!IsOne(uri, 4))
            {
                return text;
            }

            var group = JsonNode.Parse(text)!;
            group["variableGroupProjectReferences"]!.AsArray().RemoveAt(1);
            group["isShared"] = false;
            return group.ToJsonString();
        });
        await edit.EditAsync();
        await Assert.That(edit.Actions.Pending!.Form).IsNull();
        await Assert.That(edit.Actions.PendingConsequence).StartsWith("Azure DevOps did not name every project that uses it.");
    }

    [Test]
    public async Task Who_gets_it_is_what_was_just_read()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Debug", "review");
        await Assert.That(edit.Form.ReviewConsequence).DoesNotContain("also in").And.DoesNotContain("another project");
        edit.Fixtures.Capture.MapBody = (uri, text) =>
        {
            if (!IsOne(uri, 21))
            {
                return text;
            }

            var group = JsonNode.Parse(text)!;
            group["isShared"] = true;
            group["variableGroupProjectReferences"]!.AsArray().Add(JsonNode.Parse("""{"projectReference":{"id":"5a3c1e00-0000-4000-8000-000000000301","name":"Web Shop"},"name":"orders-api Staging"}"""));
            return group.ToJsonString();
        };
        await edit.SaveAsync();
        await Assert.That(edit.Form.TheirChanges.Select(d => d.InWords)).Contains("New: Project that uses it: Web Shop");
        edit.Actions.Confirm();
        await Assert.That(edit.Form.IsReviewing).IsTrue();
        await Assert.That(edit.Form.ReviewConsequence).Contains("also in Web Shop").And.Contains("If another project uses it that is not named here, do not save.");
    }

    [Test]
    public async Task A_new_name_alone_of_a_shared_group_promises_no_other_project_anything()
    {
        using var edit = await OpenAsync(4);
        await edit.EditAsync("group-name:common", "review");
        await Assert.That(edit.Form.ReviewConsequence).StartsWith("Only its name or description changes, and only in this project. It is also used in Web Shop.")
            .And.Contains("If another project uses it that is not named here, do not save.");
        await Assert.That(edit.Form.ReviewRows.Single().Note!).EndsWith("Only in this project: it stays as it is in Web Shop.");
    }

    [Test]
    public async Task The_dialog_does_not_come_back_for_a_connection_that_was_replaced_while_it_was_saved()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Refused", "review");
        var replaced = false;
        edit.Fixtures.Capture.NoAnswer = (method, _) =>
        {
            if (method == "PUT" && !replaced)
            {
                replaced = true;
                edit.Actions.ForgetUndo();
            }

            return false;
        };
        edit.Actions.Confirm();
        await edit.Actions.LastRun;
        await Assert.That(replaced).IsTrue();
        await Assert.That(edit.Actions.Pending).IsNull();
    }

    [Test]
    public async Task An_answer_that_is_not_what_was_sent_is_read_again_and_told()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Debug", "review");
        edit.Fixtures.Capture.MapBody = (uri, text) => IsOne(uri, 21) && uri.Contains("/fabrikam-sample/_apis", StringComparison.Ordinal) ? """{"id":21}""" : text;
        await edit.SaveAsync();

        await Assert.That(edit.Puts.Length).IsEqualTo(1);
        await Assert.That(edit.Said.Single()).Contains("The variable group was saved, but not everything is as it was sent: a value.");

        // The dialog stays, with the old values to copy, and sends nothing more.
        await Assert.That(edit.Actions.PendingTitle).IsEqualTo("Saved, but look at it");
        await Assert.That(edit.Actions.PendingWarning).StartsWith("The variable group was saved, but not everything is as it was sent");
        await Assert.That((edit.Form.IsShowingLeft, edit.Form.IsEditing, edit.Form.IsReviewing, edit.Actions.ConfirmCommand.CanExecute(null))).IsEqualTo((true, false, false, false));
        await edit.Form.CopyReviewCommand.ExecuteAsync(null);
        await Assert.That(edit.Test.Clipboard.Copied.Single()).IsEqualTo("Changed: Log.Level\nwas: Information\nnow: Debug");
    }

    [Test]
    public async Task A_group_with_secrets_is_edited_in_the_browser()
    {
        using var edit = await OpenAsync(18);
        await edit.EditAsync();
        await Assert.That(edit.Actions.Pending!.Form).IsNull();
        await Assert.That(edit.Actions.PendingTitle).IsEqualTo("Edit orders-api Test in the browser?");
        await Assert.That(edit.Actions.PendingConsequence).StartsWith("It has secrets.");
        edit.Actions.Confirm();
        await Wait.UntilAsync(() => edit.Test.Launcher.Opened.Count > 0);
        await Assert.That(edit.Test.Launcher.Opened.Single().AbsoluteUri).EndsWith("variableGroupId=18");
        await Assert.That(edit.Puts).IsEmpty();
    }

    [Test]
    public async Task A_secret_somebody_added_meanwhile_stops_the_edit()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("set:Log.Level=Debug", "review");
        edit.Fixtures.Capture.MapBody = (uri, text) => IsOne(uri, 21) ? text.Replace("\"value\": \"true\"", "\"value\": null, \"isSecret\": true", StringComparison.Ordinal) : text;
        await edit.SaveAsync();
        await Assert.That(edit.Puts).IsEmpty();
        await Assert.That(edit.Actions.PendingWarning).Contains("Nothing was saved.").And.Contains("It has secrets.");
        await Assert.That($"{edit.Form.LeftTitle}: {string.Join('|', edit.Form.LeftRows.Select(r => r.InWords))}").IsEqualTo("Your changes, not saved: Changed: Log.Level: Information → Debug");
        await Assert.That(edit.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    [Arguments(17, EditVariableGroup.NotAllowedReason)]
    [Arguments(12, EditVariableGroup.KeyVaultReason)]
    [Arguments(21, null)]
    public async Task Edit_says_why_it_does_not_apply(int id, string? reason)
    {
        using var edit = await OpenAsync(id);
        await Assert.That(edit.Page.Library.Detail.EditReason).IsEqualTo(reason);
        await Assert.That(edit.Fixtures.Capture.Sent.Count(s => s.Uri.Contains("actionFilter=manage", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task What_may_be_changed_is_not_known_when_Azure_DevOps_does_not_say()
    {
        using var edit = await OpenAsync(17, f => f.Capture.Status = (_, uri) => uri.Contains("actionFilter", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null);
        await Assert.That(edit.Page.Library.Detail.EditReason).IsNull();
        await Assert.That(edit.Page.Library.VisibleRows.Count).IsEqualTo(6);
    }

    [Test]
    public async Task An_empty_answer_about_the_rights_is_not_known_and_F5_asks_again()
    {
        var isEmpty = true;
        using var edit = await OpenAsync(17, f => f.Capture.MapBody = (uri, text) => isEmpty && uri.Contains("actionFilter", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : text);
        var library = edit.Page.Library;
        int Asked() => edit.Fixtures.Capture.Sent.Count(s => s.Uri.Contains("actionFilter=manage", StringComparison.Ordinal));
        await Assert.That(library.Detail.EditReason).IsNull();
        await Assert.That(Asked()).IsEqualTo(1);

        isEmpty = false;
        library.RefreshAfterWrite();
        await edit.SettleAsync();
        await Assert.That(Asked()).IsEqualTo(1);

        library.Refresh();
        await edit.SettleAsync();
        await Assert.That(Asked()).IsEqualTo(2);
        await Assert.That(library.Detail.EditReason).IsNotNull();
    }

    [Test]
    public async Task What_becomes_a_secret_keeps_its_value_until_another_is_typed()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync();
        var row = edit.Form.Rows.Single(r => r.Name == "Log.Level");
        var before = row.Value;
        row.MakeSecretCommand.Execute(null);
        await Assert.That((row.Value, row.TypingReplaces, row.Edit)).IsEqualTo((string.Empty, false, new VariableEdit.Change("Log.Level", null, null, true)));
        await Assert.That(row.Placeholder).IsEqualTo("Keeps its value, or type another");
        edit.Fill("review");
        await Assert.That(edit.Form.Problem).IsNull();
        await Assert.That(string.Join('\n', edit.Form.ReviewRows.Select(r => r.InWords + r.ToCopy))).DoesNotContain(before);

        // The copy is exact, and the hidden value is not in it.
        edit.Fill("back", "set:Api.TimeoutSeconds= 60\\n", "rename:Database.Name=Data\u200Bbase");
        await Assert.That(edit.Form.Rows.Single(r => r.Name.StartsWith("Data", StringComparison.Ordinal)).Note!).Contains("characters that cannot be seen");
        edit.Fill("review");
        await edit.Form.CopyReviewCommand.ExecuteAsync(null);
        await Assert.That(edit.Test.Clipboard.Copied.Single()).Contains("was: 30\nnow:  60\n").And.Contains("now: Data\u200Bbase").And.Contains(GroupEditRules.HiddenBefore).And.DoesNotContain(before);
        edit.Fill("back");

        // A value typed before it became one is replaced whole by the next letter; the view selects it for that.
        var typed = edit.Form.Rows.First(r => !r.IsSecret);
        typed.Value = "typed first";
        typed.MakeSecretCommand.Execute(null);
        await Assert.That(typed.TypingReplaces).IsTrue();
        typed.Value = "t";
        await Assert.That(typed.TypingReplaces).IsFalse();
    }

    [Test]
    public async Task Esc_asks_once_before_it_drops_what_was_typed_and_nothing_of_it_stays()
    {
        using var edit = await OpenAsync(21);
        await edit.EditAsync("add-secret:Api.Key");
        var form = edit.Form;
        edit.Actions.Escape();
        await Assert.That(edit.Actions.PendingWarning).StartsWith("Esc again closes and drops 1 change");
        edit.Actions.Escape();
        await edit.Actions.LastRun;
        await Assert.That(edit.Actions.Pending).IsNull();
        await Assert.That(form.Rows).IsEmpty();
        await edit.EditAsync();
        await Assert.That(edit.Form.Edits.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Nothing_of_an_edit_is_on_disk_in_the_log_or_in_a_notice()
    {
        using var edit = await OpenAsync(21);
        var said = edit.Said;
        foreach (var value in new[] { "Refused", "No answer", "invented-value" })
        {
            await edit.EditAsync($"set:Log.Level={value}", "add:Invented.Name=invented-value", "add-secret:Api.Key", "review");
            await edit.SaveAsync();
            await edit.CloseAsync();
        }

        await Assert.That(said.Count).IsEqualTo(3);
        said.Add(edit.Test.ReadLog());
        foreach (var file in Directory.EnumerateFiles(edit.Test.DataDirectory, "*", SearchOption.AllDirectories))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            said.Add(await reader.ReadToEndAsync());
        }

        await Assert.That(edit.Puts.Length).IsEqualTo(3);
        foreach (var word in new[] { "invented-value", "invented-secret", "Invented.Name", "Log.Level", "Api.Key", "orders-api Staging", "orders.staging", "permissions to perform" })
        {
            await Assert.That(said.Any(s => s.Contains(word, StringComparison.OrdinalIgnoreCase))).IsFalse().Because(word);
        }
    }
}
