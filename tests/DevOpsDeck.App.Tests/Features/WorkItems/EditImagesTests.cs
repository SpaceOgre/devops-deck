using System.Net;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// Images in the texts of the Edit form on work item 4101: uploaded by Save alone (never by Review or the check), once, and
/// kept with what was typed.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class EditImagesTests
{
    private const string Address = "https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=";

    private static ImageFile File(string name) => new(name, () => Task.FromResult<byte[]?>(SampleImages.Png(4, 3)));

    [Test]
    public async Task Review_and_its_check_upload_nothing_and_Save_uploads_then_saves_with_the_address()
    {
        await using var edit = await OpenAsync();
        await edit.Text.Images.AddAsync([File("new.png")]);

        await Assert.That(edit.Form.ReadyText).IsEqualTo("1 field changed, 1 new image");
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewConsequence).EndsWith("1 image is uploaded to Azure DevOps first, for User Story 4101.");
        await Assert.That(edit.Actions.PendingDetails).StartsWith("POST https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/wit/attachments?fileName=new.png");
        await Assert.That(edit.Writes).IsEquivalentTo(["check"], CollectionOrdering.Matching);

        edit.Confirm();
        await edit.Run;

        await Assert.That(edit.Writes).IsEquivalentTo(["check", "image", "save"], CollectionOrdering.Matching);
        await Assert.That(edit.Fixtures.Bodies[^1].Body).Contains($"![new]({Address}new.png)");
        await Assert.That(edit.Actions.LastResult!.Message).IsEqualTo("Saved User Story 4101.");
        await Assert.That(edit.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_refused_upload_saves_nothing_and_brings_the_form_back()
    {
        await using var edit = await OpenAsync();
        await edit.Text.Images.AddAsync([File("first.png"), File("not-allowed.png")]);
        await edit.ReviewAsync();
        var form = edit.Form;
        edit.Confirm();
        await Wait.UntilAsync(() => edit.Run.IsCompleted || (edit.Actions.Pending is not null && edit.Text.Images.Failure is not null), "the form comes back");

        await Assert.That(edit.Form).IsSameReferenceAs(form);
        await Assert.That(form.IsReviewing).IsFalse();
        await Assert.That(edit.Writes).IsEquivalentTo(["check", "image", "image"], CollectionOrdering.Matching);
        await Assert.That(edit.Text.Images.Failure!.Title).IsEqualTo("Not saved");

        // Without the one that is not taken: the first is not uploaded again.
        edit.Text.Images.RemoveCommand.Execute(edit.Text.Images.Rows[1]);
        await edit.ReviewAsync();
        edit.Confirm();
        await edit.Run;
        await Assert.That(edit.Writes).IsEquivalentTo(["check", "image", "image", "check", "save"], CollectionOrdering.Matching);
        await Assert.That(edit.Fixtures.Bodies[^1].Body).Contains($"![first]({Address}first.png)");
    }

    [Test]
    public async Task A_failure_is_said_for_the_form_and_counts_the_images_of_every_text()
    {
        await using var edit = await OpenAsync();
        await edit.Form.Texts[0].Images.AddAsync([File("first.png")]);
        await edit.Form.Texts[1].Images.AddAsync([File("not-allowed.png")]);
        var said = 0;
        edit.Form.Images.PropertyChanged += (_, e) => said += e.PropertyName == nameof(EditImages.Failure) ? 1 : 0;
        await edit.ReviewAsync();
        edit.Confirm();
        await Wait.UntilAsync(() => edit.Run.IsCompleted || (edit.Actions.Pending is not null && edit.Form.Images.Failure is not null), "the form comes back");

        await Assert.That(edit.Form.Images.Failure!.Detail).Contains("1 image is in Azure DevOps already and is not uploaded again.");
        await Assert.That(said).IsGreaterThan(0);

        // The review's check comes again before the next try.
        await edit.ReviewAsync();
        await Assert.That(edit.Writes).IsEquivalentTo(["check", "image", "image", "check"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_new_save_forgets_the_failure_of_a_text_that_is_not_in_it()
    {
        await using var edit = await OpenAsync();
        var (first, second) = (edit.Form.Texts[0], edit.Form.Texts[1]);
        var before = first.Text;
        await first.Images.AddAsync([File("not-allowed.png")]);
        await SaveAsync("The image could not be uploaded");

        first.Text = before;
        await second.Images.AddAsync([File("second.png")]);
        edit.Fixtures.Capture.NoAnswer = (method, uri) => method == "POST" && uri.Contains("/wit/attachments?", StringComparison.Ordinal);
        await SaveAsync("There was no clear answer to the upload of second.png");
        edit.Fixtures.Capture.NoAnswer = null;

        async Task SaveAsync(string failure)
        {
            await edit.ReviewAsync();
            edit.Confirm();
            await Wait.UntilAsync(
                () => edit.Actions.Pending is not null && edit.Form.Images.Failure?.Detail.StartsWith(failure, StringComparison.Ordinal) == true, $"the form says: {failure}");
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_save_that_lost_to_another_change_or_a_deletion_says_that_the_image_is_there(bool isDeleted)
    {
        await using var edit = await OpenAsync();
        await edit.Text.Images.AddAsync([File("new.png")]);
        await edit.ReviewAsync();
        var isChanged = false;
        edit.Fixtures.Capture.Status = (method, _) =>
        {
            isChanged |= method == "PATCH";
            return method == "PATCH" ? HttpStatusCode.Conflict : null;
        };
        edit.Fixtures.Capture.MapBody = (uri, body) =>
            !isChanged || !uri.Contains("workitemsbatch", StringComparison.Ordinal) ? body : isDeleted ? """{"count":0,"value":[]}""" : System.Text.RegularExpressions.Regex.Replace(body, "\"rev\"\\s*:\\s*\\d+", "\"rev\": 999");
        List<string> messages = [];
        edit.Actions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionPipeline.LastResult) && edit.Actions.LastResult is { } result)
            {
                messages.Add(result.Message);
            }
        };
        edit.Confirm();
        await Wait.UntilAsync(() => messages.Count > 0, "the save is refused");

        await Assert.That(messages[0]).Contains(isDeleted ? "was deleted" : "someone changed");
        await Assert.That(messages[0]).EndsWith("1 image is in Azure DevOps already and is not uploaded again.");
    }

    [Test]
    public async Task Kept_images_have_a_limit_together_and_the_oldest_go()
    {
        await using var edit = await OpenAsync();
        var store = WorkItemEditStore.For(edit.Services);
        var item = edit.Form.Kept.Base;
        var bytes = new byte[WorkItemEditStore.MaxImageBytes / 2];
        KeptEdit Kept() => new(item, new EditedChanges())
        {
            Images = new Dictionary<string, IReadOnlyList<TextImageRow>> { ["a"] = [new TextImageRow(new TextImage("a.png", bytes, ImageFormat.Png), "a.png", "later")] },
        };
        var connection = edit.Fixtures.Connection;

        await Assert.That(store.Keep(connection, 1, Kept())).IsEmpty();
        await Assert.That(store.Keep(connection, 2, Kept())).IsEmpty();
        await Assert.That(store.Keep(connection, 1, Kept())).IsEmpty(); // kept again: the newest now
        await Assert.That(store.Keep(connection, 3, Kept())).IsEquivalentTo([item.Name]);

        await Assert.That(store.Find(connection, 2)!.Images).IsNull();
        await Assert.That(store.Find(connection, 1)!.Images).IsNotNull();
        await Assert.That(store.Find(connection, 3)!.Images).IsNotNull();
        store.Discard();
    }

    [Test]
    public async Task What_was_added_is_kept_with_a_closed_form_and_what_was_uploaded_stays_by_its_address()
    {
        await using var edit = await OpenAsync();
        await edit.Text.Images.AddAsync([File("new.png")]);
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        await Assert.That(edit.Writes).IsEmpty();

        await edit.ReopenAsync();
        await Assert.That(edit.Text.Images.Rows.Single().Name).IsEqualTo("new.png");
        await Assert.That(edit.Text.Images.CountText).IsEqualTo("Uploads 1 image");

        // Saved or not is not known: opening it again compares the text as it was sent.
        await edit.ReviewAsync();
        edit.Fixtures.Capture.NoAnswer = (method, _) => method == "PATCH";
        edit.Confirm();
        await edit.Run;
        await Assert.That(edit.Actions.LastResult!.Message).Contains("in Azure DevOps already");
        edit.Fixtures.Capture.NoAnswer = null;
        await edit.ReopenAsync();
        await Assert.That(edit.Text.Text).Contains($"![new]({Address}new.png)");
        await Assert.That(edit.Text.Images.Rows).IsEmpty();
    }

    [Test]
    public async Task Start_over_takes_the_images_too()
    {
        await using var edit = await OpenAsync();
        await edit.Text.Images.AddAsync([File("new.png")]);
        edit.Form.StartOverCommand.Execute(null);
        await Assert.That(edit.Text.Images.Rows).IsEmpty();
        await Assert.That(edit.Form.HasChanges).IsFalse();
    }

    private static Task<Edit> OpenAsync() => Edit.OpenAsync();

    private sealed class Edit(DefaultFixtures fixtures, TestServices test, WorkItemItemTab tab) : IAsyncDisposable
    {
        public DefaultFixtures Fixtures => fixtures;

        public DevOpsDeck.App.Shell.AppServices Services => test.Services;

        public Task Run { get; private set; } = Task.CompletedTask;

        public ActionPipeline Actions => test.Services.Actions;

        public EditWorkItemForm Form => (EditWorkItemForm)Actions.PendingForm!;

        public EditedText Text => Form.Texts[0];

        public IReadOnlyList<string> Writes => [.. fixtures.Capture.Sent.Where(s => !s.Uri.Contains("workitemsbatch", StringComparison.Ordinal) && !s.Uri.Contains("/wiql", StringComparison.Ordinal))
            .Select(s => s.Method == "PATCH" ? s.Uri.Contains("validateOnly", StringComparison.Ordinal) ? "check" : "save"
                : s.Method == "POST" ? s.Uri.Contains("/wit/attachments?", StringComparison.Ordinal) ? "image" : "other" : string.Empty)
            .Where(s => s.Length > 0)];

        public static async Task<Edit> OpenAsync()
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var tab = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var edit = new Edit(fixtures, test, tab);
            await edit.ReopenAsync();
            return edit;
        }

        public async Task ReopenAsync()
        {
            Run = tab.Detail.Editing.RunAsync(tab.Detail.Selected!);
            await tab.Detail.Editing.Prepared;
        }

        public async Task ReviewAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Form.WhenCheckedAsync();
        }

        public void Confirm()
        {
            Actions.ConfirmCommand.Execute(null);
        }

        public async ValueTask DisposeAsync()
        {
            Actions.CancelCommand.Execute(null);
            await Run;
            tab.Dispose();
            test.Dispose();
            fixtures.Dispose();
        }
    }
}
