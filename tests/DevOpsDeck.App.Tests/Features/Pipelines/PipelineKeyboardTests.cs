using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

public class PipelineKeyboardTests
{
    [Test]
    [Arguments(Key.R, KeyModifiers.None, "rerun-failed")]
    [Arguments(Key.X, KeyModifiers.Shift, "cancel-run")]
    [Arguments(Key.O, KeyModifiers.None, "open")]
    [Arguments(Key.F, KeyModifiers.None, "focus-log-steps")]
    [Arguments(Key.Enter, KeyModifiers.None, null)]
    [Arguments(Key.X, KeyModifiers.None, null)]
    [Arguments(Key.A, KeyModifiers.None, null)]
    [Arguments(Key.T, KeyModifiers.None, null)]
    public async Task Keys_start_the_run_actions(Key key, KeyModifiers modifiers, string? expected)
    {
        await Assert.That(PipelineKeyboard.ActionFor(key, modifiers)).IsEqualTo(expected);
    }

    [Test]
    public async Task Every_action_has_its_key_and_no_key_also_moves_the_selection()
    {
        foreach (var action in PipelineActions.All)
        {
            // Copy id and Copy link are the list's own keys (Ctrl+C, Ctrl+Shift+C), the same on every page.
            if (action.Name is CopyActions.IdName or CopyActions.LinkName)
            {
                await Assert.That(ListKeyboard.CopyFor(Key.C, action.Name == CopyActions.IdName ? KeyModifiers.Control : KeyModifiers.Control | KeyModifiers.Shift)).IsEqualTo(action.Name);
                continue;
            }

            // Run new starts a build and a new tag may: they have no key, as Deploy has none, and no key starts them.
            if (action == PipelineActions.RunNew || action == PipelineActions.NewTag)
            {
                await Assert.That(action.Shortcut).IsEmpty();
                foreach (var any in Enum.GetValues<Key>())
                {
                    await Assert.That(PipelineKeyboard.ActionFor(any, KeyModifiers.None)).IsNotEqualTo(action.Name);
                    await Assert.That(PipelineKeyboard.ActionFor(any, KeyModifiers.Shift)).IsNotEqualTo(action.Name);
                }

                continue;
            }

            var (key, modifiers) = action.Shortcut == "Shift+X" ? (Key.X, KeyModifiers.Shift) : (Enum.Parse<Key>(action.Shortcut), KeyModifiers.None);
            await Assert.That(PipelineKeyboard.ActionFor(key, modifiers)).IsEqualTo(action.Name);
            await Assert.That(ListKeyboard.MoveFor(key, modifiers)).IsEqualTo(0);
        }
    }
}
