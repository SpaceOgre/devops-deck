using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The single instance's message (a fixed shape, nothing else accepted) and which runs take part; the mutex and pipe are
/// checked with a fresh identity per test, which exists only while the test runs.
/// </summary>
public class SingleInstanceTests
{
    [Test]
    public async Task Only_the_two_shapes_are_read_and_a_click_only_with_arguments_the_app_accepts()
    {
        await Assert.That(InstanceMessage.TryParse(InstanceMessage.Show, out var show)).IsTrue();
        await Assert.That(show!.ClickArguments).IsNull();

        var open = InstanceMessage.Open("kind=review-requested&item=pullrequest:4821");
        await Assert.That(open).IsEqualTo("DevOpsDeck/1 open kind=review-requested&item=pullrequest:4821");
        await Assert.That(InstanceMessage.TryParse(open, out var click)).IsTrue();
        await Assert.That(click!.ClickArguments).IsEqualTo("kind=review-requested&item=pullrequest:4821");

        string?[] refused =
        [
            null,
            string.Empty,
            "show",
            "DevOpsDeck/2 show",
            "DevOpsDeck/1 show ",
            "DevOpsDeck/1 Show",
            "DevOpsDeck/1 show\n",
            "DevOpsDeck/1 open ",
            "DevOpsDeck/1 open kind=review-requested&item=pullrequest:4821&url=https://example.com",
            "DevOpsDeck/1 open kind=nope&item=pullrequest:4821",
            "DevOpsDeck/1 open kind=review-requested&item=pullrequest:48é21",
            "DevOpsDeck/1 run calc.exe",
            "DevOpsDeck/1 " + new string('a', InstanceMessage.MaxLength),
        ];
        foreach (var text in refused)
        {
            await Assert.That(InstanceMessage.TryParse(text, out _)).IsFalse();
        }

        await Assert.That(InstanceMessage.Open("kind=review-requested&item=pullrequest:4821&x=1")).IsNull();
    }

    [Test]
    public async Task Only_an_ordinary_start_takes_part()
    {
        string[][] ordinary = [[], ["--view", "pullrequests"], ["-ToastActivated", "-Embedding"], ["--theme", "dark"]];
        foreach (var args in ordinary)
        {
            await Assert.That(SingleInstance.TakesPart(args, AppArguments.Parse(args))).IsTrue();
        }

        string[][] apart =
        [
            ["--fixtures", "fixtures/default"],
            ["--gallery"],
            ["--screenshot", "a.png"],
            ["--startup-probe", "a.txt"],
            ["--timing-probe", "a.txt", "--action", "memory"],
            ["--unregister"],
            ["--toast-check", "show"],
            ["--instance-check", "claim"],
        ];
        foreach (var args in apart)
        {
            await Assert.That(SingleInstance.TakesPart(args, AppArguments.Parse(args))).IsFalse();
        }
    }

    [Test]
    public async Task A_second_claim_is_refused_and_its_message_reaches_the_first_then_the_identity_is_free_again()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        var first = SingleInstance.TryClaim(identity);
        await Assert.That(first).IsNotNull();
        var received = new TaskCompletionSource<InstanceRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // A second claim stands for a second process: the mutex already exists.
            var second = await Task.Run(() => SingleInstance.TryClaim(identity));
            await Assert.That(second).IsNull();

            // Sent before Attach: kept for it.
            await Assert.That(SingleInstance.Send(identity, InstanceMessage.Open("kind=test")!, TimeSpan.FromSeconds(5))).IsTrue();
            first!.Attach(request => received.TrySetResult(request));
            var request = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.That(request.ClickArguments).IsEqualTo("kind=test");
        }
        finally
        {
            first?.Dispose();
        }

        using var again = await Task.Run(() => SingleInstance.TryClaim(identity));
        await Assert.That(again).IsNotNull();
    }

    [Test]
    public async Task A_message_the_app_does_not_accept_does_nothing()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        using var first = SingleInstance.TryClaim(identity)!;
        var received = new TaskCompletionSource<InstanceRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Attach(request => received.TrySetResult(request));

        // The listener takes one client at a time, in order: the refused message is read before the show.
        await Assert.That(SingleInstance.Send(identity, "DevOpsDeck/1 run calc.exe", TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(SingleInstance.Send(identity, InstanceMessage.Show, TimeSpan.FromSeconds(5))).IsTrue();
        var request = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(request.ClickArguments).IsNull();
    }

    [Test]
    public async Task Nothing_answers_when_no_instance_runs()
    {
        await Assert.That(SingleInstance.Send($"DevOpsDeck.Test.{Guid.NewGuid():N}", InstanceMessage.Show, TimeSpan.FromMilliseconds(200))).IsFalse();
    }
}
