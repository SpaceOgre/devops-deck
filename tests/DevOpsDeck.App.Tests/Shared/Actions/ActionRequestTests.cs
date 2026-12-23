using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Shared.Actions;

public class ActionRequestTests
{
    private static readonly Uri _address = new("https://dev.azure.com/contoso-demo/_apis/wit/workitems/4211?api-version=7.1");

    [Test]
    public async Task A_write_shows_the_request_as_sent_and_keeps_what_it_is_about_apart()
    {
        var plain = ActionRequest.ForWrite("Do it?", "It happens.", new WriteRequest("PUT", _address, "{\"vote\":10}"), "orders-api · Add retries", "Do", _ => Task.CompletedTask);
        var patch = ActionRequest.ForWrite("Do it?", "It happens.", new WriteRequest("PATCH", _address, "[]", "application/json-patch+json"), "Task 4211 · Fix it", "Do", _ => Task.CompletedTask);

        await Assert.That(plain.Details).IsEqualTo($"PUT {_address.AbsoluteUri}\n{{\"vote\":10}}");
        await Assert.That(plain.Subject).IsEqualTo("orders-api · Add retries");
        await Assert.That(patch.Details).IsEqualTo($"PATCH {_address.AbsoluteUri}\nContent-Type: application/json-patch+json\n[]");
        await Assert.That(patch.Subject).IsEqualTo("Task 4211 · Fix it");
        await Assert.That(plain.RequiresConfirmation).IsTrue();
    }

    [Test]
    public async Task Several_writes_show_every_request_in_order_and_keep_what_they_are_about_apart()
    {
        var second = new Uri("https://dev.azure.com/contoso-demo/_apis/wit/workitems/4212?api-version=7.1");

        var both = ActionRequest.ForWrites(
            "Do both?", "They happen.", [new WriteRequest("PATCH", _address, "{}"), new WriteRequest("PATCH", second, "[]", "application/json-patch+json")],
            "Two items", "Do", _ => Task.CompletedTask);

        await Assert.That(both.Details).IsEqualTo(
            $"PATCH {_address.AbsoluteUri}\n{{}}\n\nPATCH {second.AbsoluteUri}\nContent-Type: application/json-patch+json\n[]");
        await Assert.That(both.Subject).IsEqualTo("Two items");
    }

    [Test]
    public async Task Opening_in_the_browser_skips_the_confirmation_and_fails_with_the_address()
    {
        var opened = ActionRequest.OpenInBrowser("Task 4211", "the work item's", _address, _ => Task.FromResult(true));
        var refused = ActionRequest.OpenInBrowser("Task 4211", "the work item's", _address, _ => Task.FromResult(false));

        await Assert.That(opened.Title).IsEqualTo("Open Task 4211 in the browser");
        await Assert.That(opened.Consequence).IsEqualTo("Opens the work item's page; nothing is sent to Azure DevOps.");
        await Assert.That(opened.RequiresConfirmation).IsFalse();
        await Assert.That(opened.SuccessMessage).IsEqualTo("Opened Task 4211 in the browser.");
        await opened.Send(CancellationToken.None);
        var error = await Assert.ThrowsAsync<ActionFailedException>(() => refused.Send(CancellationToken.None));
        await Assert.That(error!.Message).IsEqualTo($"The browser did not open. The address is {_address.AbsoluteUri}");
    }
}
