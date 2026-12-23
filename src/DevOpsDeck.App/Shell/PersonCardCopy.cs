using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The window's <see cref="IPersonCardActions"/>: a copy is an <see cref="ActionRequest.Copy"/> through the action
/// pipeline (no confirmation, "Copied …" in a toast, a failure reported), as Copy id is. Its name in the log is
/// <see cref="ActionName"/>: never the person's name or sign-in name.
/// </summary>
internal sealed class PersonCardCopy(ActionPipeline actions, ITextClipboard clipboard) : IPersonCardActions
{
    /// <summary>What the log calls a copy from a person's card.</summary>
    public const string ActionName = "copy-person";

    public void Copy(string what, string text)
    {
        ArgumentNullException.ThrowIfNull(what);
        ArgumentNullException.ThrowIfNull(text);
        _ = actions.RunAsync(ActionRequest.Copy(what, text, $"Copied {text}", clipboard.SetTextAsync) with { Name = ActionName });
    }
}
