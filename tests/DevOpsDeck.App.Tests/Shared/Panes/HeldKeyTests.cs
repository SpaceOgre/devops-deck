using Avalonia.Input;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>Which key is held: a key-down of the key still held is a repeat; a key-up, another key or input elsewhere ends it.</summary>
public class HeldKeyTests
{
    [Test]
    public async Task A_second_key_down_without_a_key_up_is_a_repeat()
    {
        var held = new HeldKey();

        await Assert.That(held.Down(Key.T)).IsFalse();
        await Assert.That(held.Down(Key.T)).IsTrue();
        await Assert.That(held.Down(Key.T)).IsTrue();
        held.Up(Key.T);
        await Assert.That(held.Down(Key.T)).IsFalse();
    }

    [Test]
    public async Task Another_key_between_two_presses_or_input_elsewhere_ends_the_hold()
    {
        var held = new HeldKey();

        held.Down(Key.T);
        await Assert.That(held.Down(Key.E)).IsFalse();
        await Assert.That(held.Down(Key.T)).IsFalse();

        held.Forget();
        await Assert.That(held.Down(Key.T)).IsFalse();

        // A key-up of another key leaves the held one held.
        held.Up(Key.E);
        await Assert.That(held.Down(Key.T)).IsTrue();
    }
}
