using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// What a place shows that signs in with the Azure CLI: what it means before anything is asked, and after that what is wrong
/// and how it is repaired. Whoever shows it asks for the token; this has the window to sign in (only on a press), the command
/// to copy and the page that says how to install it.
/// </summary>
/// <param name="signIn">Opens the window.</param>
/// <param name="actions">Copies and opens the browser.</param>
/// <param name="openLink">Opens an address in the browser.</param>
/// <param name="check">Asks again: run once the window has closed.</param>
public sealed partial class AzureCliWay(AzureCliSignIn signIn, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<Task> check) : ObservableObject, IDisposable
{
    /// <summary>Said beside the button, before it is pressed.</summary>
    public const string WhatSignInDoes = "\"Sign in\" opens a window where the Azure CLI signs you in on this computer. Other tools that use it are then signed in too.";

    /// <summary>What the Azure CLI's own page of how to install it is.</summary>
    public static readonly Uri InstallPage = new("https://learn.microsoft.com/cli/azure/install-azure-cli");

    private CancellationTokenSource? _waiting;

    /// <summary>What the place calls its button that asks again: "Try again" in the line at the top, which shows no command either.</summary>
    public string AgainText { get; init; } = "Check again";

    /// <summary>Whether the place shows <see cref="Command"/>; else its Copy button is what names it.</summary>
    public bool ShowsCommand { get; init; } = true;

    /// <summary>The organisation it is for.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Intro))]
    public partial string? Organization { get; set; }

    public string Intro => $"The app uses your sign-in in the Azure CLI (az login) on this computer. It is for {Organization}.";

    /// <summary>What is wrong; null while nothing is, or nothing was asked yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(Command), nameof(CanSignIn), nameof(ShowsInstall), nameof(CheckText), nameof(IsCheckMain))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial AzureCliProblem? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>The command that repairs it, or null.</summary>
    public string? Command => Problem?.Login?.Command;

    /// <summary>Whether signing in may repair it, so the button and the command show.</summary>
    public bool CanSignIn => Command is not null;

    public bool ShowsInstall => Problem is AzureCliProblem.NotInstalled;

    /// <summary>The label of the button that asks: another after something was wrong.</summary>
    public string CheckText => HasProblem ? AgainText : "Check it";

    /// <summary>Whether that button is the main one: not where signing in is what helps.</summary>
    public bool IsCheckMain => !CanSignIn;

    /// <summary>The window is open, and the app waits for it to close.</summary>
    [ObservableProperty]
    public partial bool IsWaiting { get; private set; }

    /// <summary>What the person has to do, where the window's end cannot be seen or none opened.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>What asking gave; null: it works.</summary>
    public void Show(AzureCliProblem? problem) => (Problem, Note) = (problem, null);

    /// <summary>No longer waits for the window, which stays open.</summary>
    [RelayCommand]
    public void StopWaiting() => _waiting?.Cancel();

    public void Dispose()
    {
        _waiting?.Cancel();
        _waiting?.Dispose();
        _waiting = null;
    }

    /// <summary>Opens the window, waits for its end and asks again.</summary>
    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        if (Problem?.Login is not { } login)
        {
            return;
        }

        var waiting = _waiting = new CancellationTokenSource();
        var stop = waiting.Token;
        (IsWaiting, Note) = (true, null);
        AzureCliWindow window;
        try
        {
            window = await signIn.OpenWindowAsync(login, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            waiting.Dispose();
            _waiting = _waiting == waiting ? null : _waiting;
            IsWaiting = false;
        }

        switch (window)
        {
            case AzureCliWindow.Closed:
                await check();
                break;
            case AzureCliWindow.EndNotSeen:
                Note = $"{AgainText} when you have signed in in the other window.";
                break;
            case AzureCliWindow.NotOpened:
                Note = ShowsCommand
                    ? "No window could be opened. Run the command in a terminal, then check again."
                    : "No window could be opened. Copy az login and run it in a terminal, then try again.";
                break;
        }
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (Command is { } command && actions.Editing.Copy is { } copy)
        {
            await actions.RunAsync(ActionRequest.Copy("the command", command, "Copied the command", copy));
        }
    }

    [RelayCommand]
    private async Task HowToInstallAsync() => await actions.RunAsync(ActionRequest.OpenInBrowser("how to install the Azure CLI", "Microsoft's", InstallPage, openLink));
}
