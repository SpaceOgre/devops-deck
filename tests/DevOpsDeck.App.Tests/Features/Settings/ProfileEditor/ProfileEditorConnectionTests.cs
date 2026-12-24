using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// Settings › Team profile when the connection changes: what one session read is not shown in the next, and a form left open
/// goes on with the new connection; hidden, it does nothing.
/// </summary>
public class ProfileEditorConnectionTests
{
    private const string Profile = """
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "mergeQueue": { "statusContext": "release-train/position", "statuses": [ { "means": "placed", "text": "^Car (?<place>\\d+)$" } ] }
        }
        """;

    private static readonly Guid _other = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000009");

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task After_a_disconnect_or_for_another_person_the_texts_of_before_are_gone(bool disconnects)
    {
        using var test = Connected();
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.Edit(ProfileSection.MergeQueue);
        Post(test, 1);
        await Assert.That(Shown(editor)).IsEquivalentTo([1]);
        var lists = editor.PickLists;

        if (disconnects)
        {
            await test.Services.Connection.DisconnectAsync();
            await Assert.That(editor.PickLists).IsNull();
        }

        await SaveAsync(test, _other);
        editor.Edit(ProfileSection.MergeQueue);
        await Assert.That(ReferenceEquals(editor.PickLists, lists)).IsFalse();
        await Assert.That(Shown(editor)).IsEmpty();
        Post(test, 2);
        await Assert.That(Shown(editor)).IsEquivalentTo([2]);
    }

    [Test]
    public async Task A_form_left_open_goes_on_after_Clear_stored_lists()
    {
        using var test = Connected();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        var editor = settings.Profile;
        settings.OnShown();
        settings.SelectTab("profile");
        editor.Edit(ProfileSection.MergeQueue);
        Post(test, 1);
        var (form, lists) = (editor.MergeQueue, editor.PickLists);

        settings.SelectTab("connection");
        await test.Services.Connection.ClearCachedDataAsync();
        await Assert.That(ReferenceEquals(editor.MergeQueue, form)).IsFalse();
        await Assert.That(editor.PickLists).IsSameReferenceAs(lists);
        await Assert.That(editor.IsMergeQueueForm).IsTrue();
        await Assert.That(editor.MergeQueue!.IsShown).IsFalse();

        settings.SelectTab("profile");
        await Assert.That(Shown(editor)).IsEquivalentTo([1]);
        await Assert.That(editor.MergeQueue.Rows[0].FitsText).IsNotNull();
        Post(test, 2);
        await Assert.That(Shown(editor)).IsEquivalentTo([1, 2]);
    }

    [Test]
    public async Task The_form_listens_only_while_it_is_on_the_screen()
    {
        using var test = Connected();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        var editor = settings.Profile;
        settings.OnShown();
        settings.SelectTab("profile");
        await Assert.That(editor.MergeQueue!.IsShown).IsFalse();
        editor.Edit(ProfileSection.MergeQueue);
        await Assert.That(editor.MergeQueue.IsShown).IsTrue();

        foreach (var (what, hide, show) in new (string, Action, Action)[]
        {
            ("another tab", () => settings.SelectTab("connection"), () => settings.SelectTab("profile")),
            ("another page", settings.OnHidden, settings.OnShown),
            ("the summary", editor.Back, () => editor.Edit(ProfileSection.MergeQueue)),
            ("the JSON", () => editor.EditJson(), () => editor.Edit(ProfileSection.MergeQueue)),
            ("another form", () => editor.Edit(ProfileSection.PullRequests), () => editor.Edit(ProfileSection.MergeQueue)),
        })
        {
            hide();
            await Assert.That(editor.MergeQueue.IsShown).IsFalse().Because(what);
            show();
            await Assert.That(editor.MergeQueue.IsShown).IsTrue().Because(what);
        }
    }

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        test.Services.Connection.ApplyProfile(ProfileReader.Check(Profile, "test").Profile!.ConnectionProfile, Profile);
        return test;
    }

    private static async Task SaveAsync(TestServices test, Guid person)
    {
        var organization = AdoOrganization.TryParse("https://dev.azure.com/sample-org", out var parsed, out var error) ? parsed : throw new InvalidOperationException(error);
        await test.Services.Connection.SaveAsync(
            organization, SampleJson.Token, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, "Someone Else", person,
            ProfileReader.Check(Profile, "test").Profile!.ConnectionProfile, Profile);
    }

    private static void Post(TestServices test, int pullRequest) =>
        PostedStatuses.For(test.Services.Connection.Current!).Keep(
            pullRequest, [new GitPullRequestStatus(1, GitStatusState.Pending, $"Car {pullRequest}", new("release-train", "position"), null, null)]);

    private static List<int> Shown(ProfileEditorViewModel editor) => [.. editor.MergeQueue!.Readings.Rows.Select(r => r.PullRequest)];
}
