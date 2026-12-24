using System.IO.Pipes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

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

    /// <summary>
    /// An instance that ends may still have its pipe open when the next begins (it did 3 times in 4000 on a quiet computer): the
    /// next one must listen all the same, and what met the old pipe must reach it.
    /// </summary>
    [Test]
    public async Task A_message_that_meets_the_pipe_of_an_ending_instance_reaches_the_next_one()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        var ending = new NamedPipeServerStream(SingleInstance.PipeName(identity), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var next = SingleInstance.TryClaim(identity)!;
        var received = new TaskCompletionSource<InstanceRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        next.Attach(request => received.TrySetResult(request));
        var sent = Task.Run(() => SingleInstance.Send(identity, InstanceMessage.Show, Wait.Limit));

        // Taken by the old one, which ends without an answer.
        await ending.WaitForConnectionAsync().WaitAsync(Wait.Limit);
        await Assert.That(await ending.ReadAsync(new byte[InstanceMessage.MaxLength]).AsTask().WaitAsync(Wait.Limit)).IsGreaterThan(0);
        await Assert.That(received.Task.IsCompleted).IsFalse();
        await ending.DisposeAsync();

        await Assert.That(await sent.WaitAsync(Wait.Limit)).IsTrue();
        await Assert.That((await received.Task.WaitAsync(Wait.Limit)).ClickArguments).IsNull();
    }

    [Test]
    public async Task One_that_stops_gives_what_it_took_and_keeps_its_place()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        using var instance = SingleInstance.TryClaim(identity)!;
        await Assert.That(SingleInstance.Send(identity, InstanceMessage.Open("kind=test")!, Wait.Limit)).IsTrue();

        await Assert.That(string.Join(' ', instance.Stop().Select(r => r.ClickArguments))).IsEqualTo("kind=test");
        await Assert.That(SingleInstance.Send(identity, InstanceMessage.Show, TimeSpan.FromMilliseconds(200))).IsFalse();
        await Assert.That((SingleInstance.IsHeld(identity), instance.Stop().Count)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// It stops between taking a message and answering it: without the answer the sender would give the same one to the next
    /// instance. Stopping from inside the taking waits its two seconds, as the listener cannot end meanwhile.
    /// </summary>
    [Test]
    public async Task What_it_took_as_it_stops_is_answered()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        using var instance = SingleInstance.TryClaim(identity)!;
        instance.Attach(_ => instance.Stop());

        await Assert.That(await Task.Run(() => SingleInstance.Send(identity, InstanceMessage.Show, SingleInstance.SendTimeout))).IsTrue();
    }

    [Test]
    public async Task An_instance_that_has_ended_takes_nothing_and_leaves_its_name_free()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        var taken = 0;
        var ending = SingleInstance.TryClaim(identity)!;
        ending.Attach(_ => taken++);
        await Assert.That(SingleInstance.Send(identity, InstanceMessage.Show, Wait.Limit)).IsTrue();
        ending.Dispose();

        // Its name is free at once: a second pipe of it would be refused.
        await using var next = new NamedPipeServerStream(SingleInstance.PipeName(identity), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await Assert.That(taken).IsEqualTo(1);
    }

    [Test]
    public async Task One_that_takes_the_message_and_never_answers_is_not_waited_for_longer_than_asked()
    {
        var identity = $"DevOpsDeck.Test.{Guid.NewGuid():N}";
        await using var hung = new NamedPipeServerStream(SingleInstance.PipeName(identity), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        await Assert.That(await Task.Run(() => SingleInstance.Send(identity, InstanceMessage.Show, TimeSpan.FromMilliseconds(200))).WaitAsync(Wait.Limit)).IsFalse();
    }

    [Test]
    public async Task Nothing_answers_when_no_instance_runs()
    {
        await Assert.That(SingleInstance.Send($"DevOpsDeck.Test.{Guid.NewGuid():N}", InstanceMessage.Show, TimeSpan.FromMilliseconds(200))).IsFalse();
    }
}
