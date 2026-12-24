using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>
/// The files written for "Send to Claude" go with Disconnect and Clear stored lists; one that cannot be deleted keeps
/// neither the token nor the connection, and the notice says so.
/// </summary>
public class HandoffFilesDeletedTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Disconnect_deletes_the_token_first_and_then_the_files(bool fails)
    {
        using var test = Connected();
        var files = test.Services.Claude.Files;
        await Assert.That(files.Write(files.PathFor("job-1"), "x")).IsTrue();
        var tokenAtDelete = "not asked";
        files.DeleteFile = path =>
        {
            tokenAtDelete = test.Secrets.Read("pat/sample-org");
            if (fails)
            {
                throw new IOException("held open");
            }

            File.Delete(path);
        };
        var navigator = new RecordingNavigator();
        using var viewModel = new SettingsViewModel(test.Services, navigator);

        var disconnecting = viewModel.Connection.DisconnectAsync();
        await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("the files written for \"Send to Claude\"");
        test.Services.Actions.Confirm();
        await disconnecting;

        await Assert.That(tokenAtDelete).IsNull();
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(test.Services.Connection.Primary).IsNull();
        await Assert.That(test.Services.Settings.Current.Connection).IsNull();
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.ConnectPage);
        await Assert.That(Directory.GetFiles(files.Folder).Length).IsEqualTo(fails ? 1 : 0);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(fails
            ? "Disconnected, and the token is deleted, but the files written for Send to Claude could not all be deleted from this computer."
            : "Disconnected from sample-org.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Draft_comments_go_with_the_connection_after_being_named_and_stay_when_only_lists_are_cleared(bool disconnects)
    {
        using var test = Connected();
        var drafts = test.Services.CommentDrafts.For(test.Services.Connection.Primary!.CacheKey);
        foreach (var project in new[] { "Sample Project", "Another Project" })
        {
            drafts.Save(new DevOpsDeck.App.Shared.Drafts.CommentDraft
            {
                Id = Guid.NewGuid(),
                AuthorId = Guid.NewGuid(),
                Project = project,
                RepositoryId = Guid.NewGuid(),
                PullRequestId = 1,
                Kind = DevOpsDeck.App.Shared.Drafts.CommentDraftKind.New,
                Text = "Invented",
                SavedAt = test.Time.GetUtcNow(),
            });
        }

        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());
        var running = disconnects ? viewModel.Connection.DisconnectAsync() : viewModel.Connection.ClearCacheAsync();
        if (disconnects)
        {
            await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("2 draft comments on pull requests, never published, go too");
        }

        test.Services.Actions.Confirm();
        await running;

        await Assert.That(Directory.GetFiles(test.Services.Paths.DraftsDirectory).Length).IsEqualTo(disconnects ? 0 : 1);
        await Assert.That(drafts.All.Count).IsEqualTo(disconnects ? 0 : 2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Clear_cached_data_deletes_the_files_and_says_when_it_could_not(bool fails)
    {
        using var test = Connected();
        var files = test.Services.Claude.Files;
        await Assert.That(files.Write(files.PathFor("job-1"), "x")).IsTrue();
        if (fails)
        {
            files.DeleteFile = _ => throw new IOException("held open");
        }

        var before = test.Services.Connection.Primary;
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        var clearing = viewModel.Connection.ClearCacheAsync();
        await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("the files written for \"Send to Claude\"");
        await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("what Settings has seen the token write");
        test.Services.Actions.Confirm();
        await clearing;

        await Assert.That(Directory.GetFiles(files.Folder).Length).IsEqualTo(fails ? 1 : 0);
        await Assert.That(test.Services.Connection.Primary).IsNotNull();
        await Assert.That(test.Services.Connection.Primary).IsNotSameReferenceAs(before);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith(fails
            ? "Cleared the stored lists, but the files written for Send to Claude could not all be deleted"
            : "Cleared the stored lists of sample-org.");
    }

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }
}
