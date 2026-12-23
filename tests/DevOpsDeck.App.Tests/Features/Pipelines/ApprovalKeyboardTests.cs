using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

public class ApprovalKeyboardTests
{
    [Test]
    [Arguments(Key.A, KeyModifiers.None, "approve-deployment")]
    [Arguments(Key.X, KeyModifiers.None, "reject-deployment")]
    [Arguments(Key.O, KeyModifiers.None, "open")]
    [Arguments(Key.Enter, KeyModifiers.None, null)]
    [Arguments(Key.R, KeyModifiers.None, null)]
    [Arguments(Key.X, KeyModifiers.Shift, null)]
    public async Task Keys_start_the_approval_actions(Key key, KeyModifiers modifiers, string? expected)
    {
        await Assert.That(ApprovalKeyboard.ActionFor(key, modifiers)).IsEqualTo(expected);
    }

    [Test]
    public async Task Every_action_has_its_key_and_no_key_also_moves_the_selection()
    {
        foreach (var action in ApprovalActions.All)
        {
            // Copy id and Copy link are the list's own keys (Ctrl+C, Ctrl+Shift+C), the same on every page.
            if (action.Name is CopyActions.IdName or CopyActions.LinkName)
            {
                await Assert.That(ListKeyboard.CopyFor(Key.C, action.Name == CopyActions.IdName ? KeyModifiers.Control : KeyModifiers.Control | KeyModifiers.Shift)).IsEqualTo(action.Name);
                continue;
            }

            var key = Enum.Parse<Key>(action.Shortcut);
            await Assert.That(ApprovalKeyboard.ActionFor(key, KeyModifiers.None)).IsEqualTo(action.Name);
            await Assert.That(ListKeyboard.MoveFor(key, KeyModifiers.None)).IsEqualTo(0);
        }
    }
}
