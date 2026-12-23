using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>
/// Settings' Show technical details: off until ticked, saved, followed by the pipeline (also with a dialog open) and
/// offered by the palette. It changes what a dialog shows, never what is sent, whether it asks, or what is logged.
/// </summary>
public class TechnicalDetailsTests
{
    private const string Body = "{\"vote\":10}";
    private static readonly Uri _uri = new("https://dev.azure.com/sample-org/x?api-version=7.1");

    [Test]
    public async Task The_setting_is_off_by_default_also_for_an_older_settings_file_and_is_saved()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await Assert.That(AppSettings.Default.ShowTechnicalDetails).IsFalse();
        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        await Assert.That(new SettingsStore(path).Current.ShowTechnicalDetails).IsFalse();

        new SettingsStore(path).Update(s => s with { ShowTechnicalDetails = true });
        await Assert.That(new SettingsStore(path).Current.ShowTechnicalDetails).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"showTechnicalDetails\": true");
    }

    [Test]
    public async Task The_checkbox_and_the_action_save_at_once_and_an_open_dialog_follows()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());
        var pipeline = test.Services.Actions;
        await Assert.That(viewModel.General.ShowTechnicalDetails).IsFalse();
        await Assert.That(pipeline.ShowTechnicalDetails).IsFalse();

        var running = pipeline.RunAsync(Vote(_ => Task.CompletedTask));
        await Assert.That(pipeline.PendingRequestText).IsNull();
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api · Add retries");

        var changed = new List<string?>();
        pipeline.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        viewModel.General.ShowTechnicalDetails = true;

        await Assert.That(test.Services.Settings.Current.ShowTechnicalDetails).IsTrue();
        await Assert.That(changed).Contains(nameof(ActionPipeline.PendingRequestText));
        await Assert.That(changed).Contains(nameof(ActionPipeline.PendingShowsRequest));
        await Assert.That(pipeline.PendingShowsRequest).IsTrue();
        await Assert.That(pipeline.PendingRequestText).IsEqualTo($"PUT {_uri.AbsoluteUri}\n{Body}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api · Add retries");

        await Assert.That(viewModel.StartAction("technical-details:off")).IsTrue();
        await Assert.That(viewModel.General.ShowTechnicalDetails).IsFalse();
        await Assert.That(pipeline.PendingRequestText).IsNull();
        await Assert.That(viewModel.StartAction("technical-details:on")).IsTrue();
        await Assert.That(test.Services.Settings.Current.ShowTechnicalDetails).IsTrue();
        await Assert.That(viewModel.StartAction("technical-details:maybe")).IsFalse();

        pipeline.Cancel();
        await running;
    }

    [Test]
    public async Task The_palette_offers_to_show_or_hide_them_whichever_applies()
    {
        using var test = new TestServices();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        await shell.WhenIdleAsync();

        var show = shell.BuildCommands().Single(c => c.Title == SettingsFeature.ShowTechnicalDetailsTitle);
        await Assert.That(shell.BuildCommands().Any(c => c.Title == SettingsFeature.HideTechnicalDetailsTitle)).IsFalse();
        show.Run();

        await Assert.That(test.Services.Settings.Current.ShowTechnicalDetails).IsTrue();
        await Assert.That(test.Services.Actions.ShowTechnicalDetails).IsTrue();
        await Assert.That(shell.BuildCommands().Any(c => c.Title == SettingsFeature.ShowTechnicalDetailsTitle)).IsFalse();
        shell.BuildCommands().Single(c => c.Title == SettingsFeature.HideTechnicalDetailsTitle).Run();
        await Assert.That(test.Services.Settings.Current.ShowTechnicalDetails).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task The_setting_changes_neither_whether_it_asks_nor_what_is_sent(bool technical)
    {
        var pipeline = new ActionPipeline { ShowTechnicalDetails = technical };
        var sent = 0;

        var running = pipeline.RunAsync(Vote(_ =>
        {
            sent++;
            return Task.CompletedTask;
        }));

        await Assert.That(pipeline.IsConfirming).IsTrue();
        await Assert.That(sent).IsEqualTo(0);
        await Assert.That(pipeline.PendingDetails).IsEqualTo($"PUT {_uri.AbsoluteUri}\n{Body}");
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(sent).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task The_dry_run_and_the_typed_name_hold_in_both(bool technical)
    {
        var pipeline = new ActionPipeline { ShowTechnicalDetails = technical };
        var form = new ActionFormTests.SampleForm { Name = "Prod" };
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send"));

        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.TypedName = "Prod";
        await Assert.That(pipeline.CanConfirm).IsFalse();
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
        await Assert.That(pipeline.CanConfirm).IsTrue();

        // A changed choice needs the check again, seen or not; a changed setting does not.
        pipeline.ShowTechnicalDetails = !technical;
        await Assert.That(pipeline.CanConfirm).IsTrue();
        form.Value = "b";
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.TypedName = "prod";
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(form.Sent).IsEmpty();

        pipeline.Cancel();
        await running;
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task The_log_never_holds_the_request(bool technical)
    {
        using var test = new TestServices();
        var pipeline = new ActionPipeline { ShowTechnicalDetails = technical, Log = test.Log };

        var running = pipeline.RunAsync(Vote(_ => throw new ActionFailedException("Refused.")) with { Name = "approve" });
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Failed);

        var log = test.ReadLog();
        await Assert.That(log).Contains("approve");
        await Assert.That(log).DoesNotContain(_uri.Host);
        await Assert.That(log).DoesNotContain("api-version");
        await Assert.That(log).DoesNotContain(Body);
        await Assert.That(log).DoesNotContain("orders-api · Add retries");
    }

    [Test]
    public async Task The_message_box_says_who_a_chosen_mention_mentions_and_a_name_typed_by_hand_mentions_nobody()
    {
        var pipeline = new ActionPipeline();
        var action = ActionRequest.ForWriteWithMessage(
            "Reply?",
            "Adds your comment.",
            text => new WriteRequest("POST", _uri, text),
            "!4821",
            "Reply",
            "Comment",
            "Write a reply",
            (_, _) => Task.CompletedTask).WithMentions(new MentionLookup(null, []));
        var running = pipeline.RunAsync(action);

        pipeline.Comment = "Hi @Robin Sample";
        await Assert.That(pipeline.PendingMentionsText).IsNull();

        var changed = new List<string?>();
        pipeline.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var id = Guid.Parse("5a3c1e00-0000-4000-8000-000000000042");
        pipeline.Mentions!.Draft.Mark(3, id, "Robin Sample");

        await Assert.That(pipeline.PendingMentionsText).IsEqualTo("Mentions Robin Sample");
        await Assert.That(changed).Contains(nameof(ActionPipeline.PendingMentionsText));
        await Assert.That(pipeline.PendingDetails!).Contains($"@<{id}>", StringComparison.OrdinalIgnoreCase);
        pipeline.Cancel();
        await running;
    }

    [Test]
    public async Task Two_people_with_one_name_are_two_mentions_told_apart_by_sign_in_name_and_one_person_twice_is_one()
    {
        var first = Guid.Parse("5a3c1e00-0000-4000-8000-000000000042");
        var second = Guid.Parse("5a3c1e00-0000-4000-8000-000000000043");
        var pipeline = new ActionPipeline();
        var action = ActionRequest.ForWriteWithMessage(
            "Reply?",
            "Adds your comment.",
            text => new WriteRequest("POST", _uri, text),
            "!4821",
            "Reply",
            "Comment",
            "Write a reply",
            (_, _) => Task.CompletedTask).WithMentions(new MentionLookup(
                null, [], id => id == first ? "robin@fabrikam.example" : "robin.sample2@fabrikam.example"));
        var running = pipeline.RunAsync(action);
        const string text = "@Robin Sample and @Robin Sample";
        pipeline.Comment = text;
        var draft = pipeline.Mentions!.Draft;

        draft.Mark(0, first, "Robin Sample");
        draft.Mark(text.LastIndexOf('@'), first, "Robin Sample");
        await Assert.That(pipeline.PendingMentionsText).IsEqualTo("Mentions Robin Sample");

        draft.Mark(text.LastIndexOf('@'), second, "Robin Sample");
        await Assert.That(pipeline.PendingMentionsText)
            .IsEqualTo("Mentions Robin Sample (robin@fabrikam.example), Robin Sample (robin.sample2@fabrikam.example)");
        pipeline.Cancel();
        await running;
    }

    [Test]
    public async Task Auto_complete_says_what_it_keeps_that_only_the_request_would_show()
    {
        await Assert.That(SetAutoComplete.Kept(new GitPullRequestCompletionOptions())).IsEqualTo(string.Empty);
        await Assert.That(SetAutoComplete.Kept(new GitPullRequestCompletionOptions { AutoCompleteIgnoreConfigIds = [31] }))
            .IsEqualTo(" As before, it does not wait for 1 optional check.");
        await Assert.That(SetAutoComplete.Kept(new GitPullRequestCompletionOptions { AutoCompleteIgnoreConfigIds = [31, 33], MergeCommitMessage = "Validate currency codes" }))
            .IsEqualTo(" As before, it does not wait for 2 optional checks. The merge commit message stays: \"Validate currency codes\"");
    }

    private static ActionRequest Vote(Func<CancellationToken, Task> send) =>
        ActionRequest.ForWrite("Approve !1?", "Azure DevOps records it.", new WriteRequest("PUT", _uri, Body), "orders-api · Add retries", "Approve", send);
}
