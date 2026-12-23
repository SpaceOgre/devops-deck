using Avalonia.Input;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class ListKeyboardTests
{
    [Test]
    [Arguments(Key.J, KeyModifiers.None, 1)]
    [Arguments(Key.Down, KeyModifiers.None, 1)]
    [Arguments(Key.K, KeyModifiers.None, -1)]
    [Arguments(Key.Up, KeyModifiers.None, -1)]
    [Arguments(Key.J, KeyModifiers.Shift, 0)]
    [Arguments(Key.A, KeyModifiers.None, 0)]
    public async Task J_k_and_the_arrows_move_one_row(Key key, KeyModifiers modifiers, int expected)
    {
        await Assert.That(ListKeyboard.MoveFor(key, modifiers)).IsEqualTo(expected);
    }
}
