using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Confirms a dialog that is expected to open again with everything in it.</summary>
internal static class ComeBack
{
    public static async Task ConfirmAndComeBackAsync(this ActionPipeline actions)
    {
        var back = new TaskCompletionSource<bool>();
        void Look(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ActionPipeline.Pending) && actions.IsConfirming)
            {
                back.TrySetResult(true);
            }
        }

        var running = actions.LastRun;
        actions.PropertyChanged += Look;
        try
        {
            actions.Confirm();
            await Wait.ForAsync(Task.WhenAny(back.Task, running));
            if (!back.Task.IsCompleted)
            {
                throw new InvalidOperationException($"The dialog did not come back: {await running}, {actions.LastResult?.Message}");
            }

            // What opens it goes on: its text, its images.
            await Wait.UntilAsync(() => !actions.IsSending && actions.Comment.Length > 0);
        }
        finally
        {
            actions.PropertyChanged -= Look;
        }
    }
}
