using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>A toast's click: its arguments checked, then the item opened at once or once the app has loaded.</summary>
public class NotificationClicksTests
{
    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            SampleConnection.Seed(Test);
            Test.Services.Connection.LoadSaved();
            Service = new NotificationService([], Test.Services, Navigator);
            Service.Start();
            Clicks = new NotificationClicks(Service, Log);
        }

        public TestServices Test { get; } = new();

        public RecordingNavigator Navigator { get; } = new();

        public MemoryLog Log { get; } = new();

        public NotificationService Service { get; }

        public NotificationClicks Clicks { get; }

        public void Dispose()
        {
            Service.Dispose();
            Test.Dispose();
        }
    }

    [Test]
    public async Task A_click_while_running_opens_the_item_beside()
    {
        using var setup = new Setup();
        setup.Clicks.Ready();

        await Assert.That(setup.Clicks.Receive("kind=review-requested&item=pullrequest:4821")).IsTrue();

        await Assert.That(setup.Navigator.OpenedBeside.Select(i => i.ToString())).IsEquivalentTo(["pullrequest:4821"]);
    }

    [Test]
    public async Task A_click_that_started_the_app_waits_for_the_first_page()
    {
        using var setup = new Setup();

        await Assert.That(setup.Clicks.Receive("kind=my-run-failed&item=pipelinerun:9117")).IsTrue();
        await Assert.That(setup.Navigator.OpenedBeside).IsEmpty();
        await Assert.That(setup.Clicks.Pending).IsNotNull();

        setup.Clicks.Ready();

        await Assert.That(setup.Navigator.OpenedBeside.Select(i => i.ToString())).IsEquivalentTo(["pipelinerun:9117"]);
        await Assert.That(setup.Clicks.Pending).IsNull();
        setup.Clicks.Ready();
        await Assert.That(setup.Navigator.OpenedBeside).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_summarys_click_opens_nothing_beside()
    {
        using var setup = new Setup();
        setup.Clicks.Ready();

        // No feeds in this setup, so the kind's page is unknown: nothing opens, and nothing throws.
        await Assert.That(setup.Clicks.Receive("kind=review-requested")).IsTrue();
        await Assert.That(setup.Clicks.Receive("kind=test")).IsTrue();
        await Assert.That(setup.Navigator.OpenedBeside).IsEmpty();
    }

    [Test]
    [Arguments("kind=review-requested&item=pullrequest:4821&url=https://example.com")]
    [Arguments("kind=nope&item=pullrequest:4821")]
    [Arguments("")]
    [Arguments(null)]
    public async Task Refused_arguments_open_nothing_and_are_not_logged(string? arguments)
    {
        using var setup = new Setup();
        setup.Clicks.Ready();

        await Assert.That(setup.Clicks.Receive(arguments)).IsFalse();

        await Assert.That(setup.Navigator.OpenedBeside).IsEmpty();
        await Assert.That(setup.Log.Lines).IsEquivalentTo(["Warning notifications: A notification's click carried arguments the app does not accept; it opened nothing."]);
    }
}
