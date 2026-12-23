using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>What a feature needs of local checkouts: the links, the editor, the pickers and the link dialog.</summary>
public sealed class LocalCheckouts(CheckoutService service, IEditorLauncher editor, IFileDialogs dialogs)
{
    public CheckoutService Service { get; } = service ?? throw new ArgumentNullException(nameof(service));

    public IEditorLauncher Editor { get; } = editor ?? throw new ArgumentNullException(nameof(editor));

    public IFileDialogs Dialogs { get; } = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

    public LinkPrompt Prompt { get; } = new();

    /// <summary>The window got the focus back: what was read from the folders may have changed meanwhile.</summary>
    public event EventHandler? Refocused;

    public void Refocus() => Refocused?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Shows the "Link a folder" dialog; true once linked, false when cancelled or another dialog of it is open.
    /// </summary>
    public Task<bool> AskForFolderAsync(RepositoryRef repository, bool thenOpens, LinkFolderMode mode = LinkFolderMode.Open) =>
        Prompt.IsOpen ? Task.FromResult(false) : Prompt.AskAsync(new LinkFolderViewModel(Service, Dialogs, repository, thenOpens, mode));
}

/// <summary>The "Link a folder" dialog the window draws: one at a time.</summary>
public sealed partial class LinkPrompt : ObservableObject
{
    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial LinkFolderViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    public async Task<bool> AskAsync(LinkFolderViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (IsOpen)
        {
            return false;
        }

        Current = dialog;
        try
        {
            return await dialog.Completed;
        }
        finally
        {
            Current = null;
            dialog.Dispose();
        }
    }

    /// <summary>Closes the dialog without linking (another connection, another action).</summary>
    public void Close() => Current?.Cancel();
}
