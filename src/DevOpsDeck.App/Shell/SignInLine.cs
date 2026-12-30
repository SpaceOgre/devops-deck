using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The line at the top of the window while the connection's sign-in with the Azure CLI does not work: what is wrong, from when
/// the lists are, and how it is repaired. The lists stay. Without a network there is none: that says nothing about the sign-in.
/// </summary>
public sealed partial class SignInLine : ObservableObject, IDisposable
{
    private readonly ConnectionService _connection;
    private readonly SyncEngine _sync;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private AzureCliCredential? _of;
    private DateTimeOffset? _lastRead;

    public SignInLine(ConnectionService connection, SyncEngine sync, ActionPipeline actions, Func<Uri, Task<bool>> openLink)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        Way = new AzureCliWay(connection.AzureCli, actions, openLink, () => TryAgainCommand.ExecuteAsync(null)) { AgainText = "Try again", ShowsCommand = false };
        Way.PropertyChanged += (_, _) => OnPropertyChanged(nameof(OffersSettings));
        connection.Changed += OnConnectionChanged;
        connection.PropertyChanged += OnConnectionPropertyChanged;
        sync.ReadEnded += OnReadEnded;
        Follow();
    }

    /// <summary>It works again: the pages read what they could not.</summary>
    public event EventHandler? Repaired;

    /// <summary>The person wants to sign in in another way: Settings has it.</summary>
    public event EventHandler? SettingsAsked;

    /// <summary>Whether the button to Settings shows: signing in to the Azure CLI again does not help.</summary>
    public bool OffersSettings => Way.HasProblem && !Way.CanSignIn;

    [RelayCommand]
    private void ChangeInSettings() => SettingsAsked?.Invoke(this, EventArgs.Empty);

    /// <summary>The window to sign in, and the command.</summary>
    public AzureCliWay Way { get; }

    /// <summary>This, while there is something to say; else null, and nothing is drawn.</summary>
    [ObservableProperty]
    public partial SignInLine? Shown { get; private set; }

    /// <summary>What to do, and from when the lists are.</summary>
    [ObservableProperty]
    public partial string Detail { get; private set; } = string.Empty;

    /// <summary>How the last press ended while the line stays: it must not look as if nothing had happened.</summary>
    [ObservableProperty]
    public partial string? Tried { get; private set; }

    /// <summary>Asks the Azure CLI at once.</summary>
    [RelayCommand]
    private async Task TryAgainAsync()
    {
        if (_of is not { } of)
        {
            return;
        }

        Tried = "Checking…";
        try
        {
            await of.TryAgainAsync();
        }
        catch (ObjectDisposedException)
        {
            // Another connection came meanwhile, and Follow has said what there is to say of it.
            return;
        }

        if (ReferenceEquals(of, _of))
        {
            Read();
            Tried = of.Problem is null ? null
                : of.Problem is AzureCliProblem.NotAsked unasked ? unasked.Text
                : $"Tried again at {Time(_sync.Time.GetUtcNow())}: it does not work yet.";
        }
    }

    public void Dispose()
    {
        _connection.Changed -= OnConnectionChanged;
        _connection.PropertyChanged -= OnConnectionPropertyChanged;
        _sync.ReadEnded -= OnReadEnded;
        _of?.ProblemChanged -= OnProblemChanged;
        Way.Dispose();
    }

    private void OnConnectionChanged(object? sender, EventArgs e) => Follow();

    // The saved connection, loaded after the window was made, only says that it is there.
    private void OnConnectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConnectionService.Primary))
        {
            Follow();
        }
    }

    private void OnReadEnded(object? sender, SyncReadEnd end)
    {
        if (end.Succeeded)
        {
            _lastRead = _sync.Time.GetUtcNow();
        }
    }

    private void Follow()
    {
        if (ReferenceEquals(_of, _connection.CliSignIn))
        {
            return;
        }

        _of?.ProblemChanged -= OnProblemChanged;
        _of = _connection.CliSignIn;
        _of?.ProblemChanged += OnProblemChanged;
        Way.StopWaiting();
        (Way.Organization, Tried, Shown, _lastRead) = (_connection.Primary?.Organization.Name, null, null, null);
        Way.Show(null);
        Read();
    }

    // On whatever thread found out.
    private void OnProblemChanged(object? sender, EventArgs e)
    {
        if (_ui is null || _ui == SynchronizationContext.Current)
        {
            Changed(sender);
            return;
        }

        _ui.Post(_ => Changed(sender), null);
    }

    private void Changed(object? sender)
    {
        if (ReferenceEquals(sender, _of))
        {
            Read();
        }
    }

    private void Read()
    {
        var problem = _of?.Problem;
        if (problem is AzureCliProblem.NotAsked)
        {
            // It says nothing about the sign-in: what was said before still holds.
            return;
        }

        if (problem is null)
        {
            var wasShown = Shown is not null;
            Way.StopWaiting();
            Way.Show(null);
            (Shown, Tried) = (null, null);
            if (wasShown && _of is not null)
            {
                Repaired?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        if (problem != Way.Problem)
        {
            Way.Show(problem);
            var seen = _lastRead is { } read ? $"You see what was read at {Time(read)}." : "You see what was read before.";
            Detail = problem is AzureCliProblem.Expired ? seen : $"{problem.Advice} {seen}";
        }

        Shown = this;
    }

    private string Time(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, _sync.Time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
