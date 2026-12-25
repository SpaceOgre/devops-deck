using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// Moving to another project or team: a plan that would be lost is asked about before anything changes, and then there is no
/// Undo. Applying a profile file: nothing changes when its project cannot be used, and one there already is asked about.
/// </summary>
public class ConnectionSwitcherTests
{
    private static readonly ConnectOption _project = new(SampleConnection.ProjectId, "Sample Project");

    private static readonly ConnectOption _alpha = new(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000201"), "Alpha Team");

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task An_unsent_plan_is_asked_about_before_the_switch_and_then_there_is_no_undo(bool confirm)
    {
        using var test = Connected();
        var plan = new Plan();
        var switcher = new ConnectionSwitcher(test.Services.Connection, test.Services.Actions, [plan], test.Services.KeptProfile);

        var switching = switcher.SwitchAsync(_project, _alpha, keepProfile: true);

        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Discard your plan and switch?");
        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(plan.IsDiscarded).IsFalse();
        if (confirm)
        {
            test.Services.Actions.Confirm();
        }
        else
        {
            test.Services.Actions.Cancel();
        }

        await Assert.That(await switching).IsEqualTo(confirm);
        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo(confirm ? "Alpha Team" : "Sample Project Team");
        await Assert.That(plan.IsDiscarded).IsEqualTo(confirm);
        await Assert.That(test.Services.Actions.PendingUndo).IsNull();
        if (confirm)
        {
            await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Now Alpha Team. Your plan was dropped.");
        }
    }

    [Test]
    public async Task The_project_and_team_in_use_are_not_saved_again()
    {
        using var test = Connected();
        var before = test.Services.Connection.Primary!;

        var switched = await test.Services.Switcher.SwitchAsync(_project, new ConnectOption(before.TeamId, before.Team), keepProfile: true);

        await Assert.That(switched).IsFalse();
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
    }

    [Test]
    public async Task Without_a_saved_token_the_old_one_stays_and_the_notice_says_why()
    {
        using var test = Connected();
        var before = test.Services.Connection.Primary!;
        test.Secrets.Delete("pat/sample-org");

        await Assert.That(await test.Services.Switcher.SwitchAsync(_project, _alpha, keepProfile: true)).IsFalse();

        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(test.Services.Actions.LastResult.Message).Contains("No saved token for sample-org");
    }

    [Test]
    [Arguments("Nobody's Project", false, "Its project, Nobody's Project, was not found in sample-org, or the token cannot see it.")]
    [Arguments("Zeta Project", true, "Its project could not be read.")]
    [Arguments("Zeta Project", false, "Zeta Project has no team the token can see.")]
    public async Task A_profile_whose_project_cannot_be_used_changes_nothing_and_says_why(string project, bool refused, string why)
    {
        var handler = SampleJson.Organisation();
        if (refused)
        {
            handler.Status("_apis/projects", HttpStatusCode.Forbidden);
        }

        using var test = Connected(handler);
        ApplyKept(test);
        var before = test.Services.Connection.Primary;
        var (profile, text) = Read(ImportText.Replace("Sample Project", project, StringComparison.Ordinal));

        await Assert.That(await test.Services.Switcher.ApplyAsync(profile, text, "Imported")).IsFalse();

        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(KeptText);
        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(test.Services.Actions.LastResult.Message).StartsWith($"Imported was not applied, and nothing was changed. {why}");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_profile_there_already_is_replaced_only_after_a_question_that_offers_its_export(bool confirm)
    {
        using var folder = new TempFolder();
        using var test = Connected();
        ApplyKept(test);
        var file = folder.File("kept.profile.json");
        test.Dialogs.NextSave = file;
        var before = test.Services.Connection.Primary;
        var (profile, text) = Read(ImportText);
        var actions = test.Services.Actions;

        var applying = test.Services.Switcher.ApplyAsync(profile, text, "Imported");
        await Assert.That(actions.Pending!.Title).IsEqualTo("Replace the team profile \"Kept\"?");
        await Assert.That(actions.Pending.StartsOnCancel).IsTrue();
        await actions.RunOfferCommand.ExecuteAsync(null);
        await Assert.That(await File.ReadAllTextAsync(file)).Contains("queue/kept");
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        if (confirm)
        {
            actions.Confirm();
        }
        else
        {
            actions.Cancel();
        }

        await Assert.That(await applying).IsEqualTo(confirm);
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(confirm ? ImportText : KeptText);
        await Assert.That(test.Services.Connection.Primary!.Profile.MergeQueue!.StatusContext).IsEqualTo(confirm ? "queue/imported" : "queue/kept");
        await Assert.That(test.Handler.Requests).IsEmpty();
    }

    private const string KeptText =
        """{ "name": "Kept", "organizationUrl": "https://dev.azure.com/sample-org", "project": "Sample Project", "team": "Sample Project Team", "mergeQueue": { "statusContext": "queue/kept" } }""";

    private const string ImportText =
        """{ "name": "Imported", "organizationUrl": "https://dev.azure.com/sample-org", "project": "Sample Project", "mergeQueue": { "statusContext": "queue/imported" } }""";

    private static (Profile Profile, string Text) Read(string text) => (ProfileReader.Check(text, "Profile").Profile!, text);

    private static void ApplyKept(TestServices test) => test.Services.Connection.ApplyProfile(Read(KeptText).Profile.ConnectionProfile, KeptText);

    private static TestServices Connected(RouteHandler? handler = null)
    {
        var test = new TestServices(handler ?? SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }

    private sealed class Plan : IUnsentDraft
    {
        public bool IsDiscarded { get; private set; }

        public string? Unsent => IsDiscarded ? null : "1 story moved, nothing sent yet";

        public string Noun => "plan";

        public string? PageKey => "sprints";

        public string? ShowAction => "view:plan";

        public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => teamId == SampleConnection.TeamId;

        public void Discard() => IsDiscarded = true;

        public string? PlannedFor(ActiveConnection project, int workItemId) => null;

        public void Remove(ActiveConnection project, int workItemId)
        {
        }
    }
}
