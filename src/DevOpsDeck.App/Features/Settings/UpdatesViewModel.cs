using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The updates on Settings › About: the version on offer with what is new, what went wrong, and the choices. It shows
/// <see cref="UpdateService.State"/> and keeps nothing of its own.
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject, IDisposable
{
    /// <summary>The line under "Look for new versions".</summary>
    public const string LookNote = "Asks GitHub once a day. Nothing about you or your work is sent.";

    private const double Megabyte = 1024 * 1024;

    // An empty name: every property.
    private static readonly PropertyChangedEventArgs _all = new(string.Empty);

    private readonly AppServices _services;
    private readonly UpdateService _updates;

    public UpdatesViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _updates = services.Updates;
        _updates.Changed += OnChanged;
    }

    /// <summary>Whether a newer version is known: its card shows, and the menu's dot.</summary>
    public bool HasOffer => State.Offer is not null;

    /// <summary>What a screen reader says of the menu's dot.</summary>
    public string? Note => HasOffer ? "A new version is out" : null;

    public string OfferTitle => State.Phase switch
    {
        UpdatePhase.Downloading => $"Downloading version {Offered}",
        UpdatePhase.Ready => $"Version {Offered} is downloaded",
        _ => $"Version {Offered} is out",
    };

    public string OfferDetail => State switch
    {
        { Offer: null } => string.Empty,
        { Ability: UpdateAbility.Tells } => $"You have {Current}. Download it and replace the app in Applications.",
        { Phase: UpdatePhase.Downloading } => $"You have {Current}. {State.Percent} % of {Size}.",
        { Phase: UpdatePhase.Ready } => $"You have {Current}. Checked, {Size}. To use it, close the app and unpack the file over it.",
        _ => $"You have {Current}. The download is {Size}.",
    };

    /// <summary>What is new, as plain text: the file is signed, and yet its text is only shown.</summary>
    public IReadOnlyList<string> New => State.Offer?.New ?? [];

    public bool HasNew => New.Count > 0;

    public string EverythingText => $"Everything in {Offered}";

    public bool CanSkip => HasOffer && State.Phase != UpdatePhase.Downloading;

    public bool CanDownload => State is { Ability: UpdateAbility.Downloads, Phase: UpdatePhase.Out };

    public bool CanStop => State.Phase == UpdatePhase.Downloading;

    public bool CanOpenFolder => State.Phase == UpdatePhase.Ready;

    /// <summary>A Mac: the person fetches it.</summary>
    public bool CanFetch => HasOffer && State.Ability == UpdateAbility.Tells;

    public bool HasProblem => State.Problem != UpdateProblem.None;

    public string ProblemTitle => State.Problem switch
    {
        UpdateProblem.NoAnswer => "GitHub did not answer",
        UpdateProblem.NotTrusted => "The newest version could not be checked",
        UpdateProblem.BrokeOff => $"The download of version {Offered} broke off",
        UpdateProblem.NotAsPublished => $"Version {Offered} was not kept",
        UpdateProblem.NotSaved => $"Version {Offered} could not be saved",
        _ => string.Empty,
    };

    public string ProblemDetail => State.Problem switch
    {
        UpdateProblem.NoAnswer => "Look again later.",
        UpdateProblem.NotTrusted => "Its signature is not the one this app knows, so it is not offered.",
        UpdateProblem.BrokeOff => "Nothing of it was kept. Try again later.",
        UpdateProblem.NotAsPublished => "The download is not the one that was published, so it was deleted.",
        UpdateProblem.NotSaved => "The file could not be written. Is there room on the disk?",
        _ => string.Empty,
    };

    /// <summary>Whether the browser helps: not where GitHub did not answer or the disk is full.</summary>
    public bool ProblemHasPage => State.Problem is UpdateProblem.NotTrusted or UpdateProblem.NotAsPublished;

    /// <summary>Whether this copy looks for new versions at all.</summary>
    public bool CanLook => State.CanLook;

    public bool CanDownloadByItself => State.Ability == UpdateAbility.Downloads;

    public bool Looks
    {
        get => _updates.Options.Look;
        set
        {
            if (value != Looks)
            {
                _updates.SetLook(value);
            }
        }
    }

    public bool DownloadsByItself
    {
        get => _updates.Options.Download;
        set
        {
            if (value != DownloadsByItself)
            {
                _ = _updates.SetDownloadAsync(value);
            }
        }
    }

    public string VersionTitle => State.Ability == UpdateAbility.OwnBuild ? $"Version {Current}, built from the source" : $"Version {Current}";

    public string VersionNote => State switch
    {
        { Ability: UpdateAbility.OwnBuild } => "Updates are for downloaded versions only",
        { Ability: UpdateAbility.NoKey } => "This version cannot update itself",
        { IsLooking: true } => "Looking…",
        { IsNewest: true } => $"This is the newest version. {LastLooked}",
        _ => LastLooked,
    };

    private UpdateState State => _updates.State;

    private static string Current => AppVersion.Current;

    private string Offered => State.Offer?.Version.ToString() ?? string.Empty;

    private string Size => string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, Math.Round((State.Offer?.File.Size ?? 0) / Megabyte))} MB");

    private string LastLooked
    {
        get
        {
            if (_updates.Options.LastLooked is not { } looked)
            {
                return "Not looked yet";
            }

            var at = Local(looked);
            var day = at.Date == Local(_services.Time.GetUtcNow()).Date ? "today" : at.ToString("d MMM", CultureInfo.InvariantCulture);
            return $"Last looked {day} at {at.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanLookNow))]
    private Task LookNowAsync() => _updates.LookNowAsync();

    private bool CanLookNow() => State is { CanLook: true, IsLooking: false } && State.Phase != UpdatePhase.Downloading;

    // Not the command of an awaited task: Stop has to work meanwhile, and the state says when it is done.
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Download() => _ = _updates.DownloadAsync();

    [RelayCommand]
    private void Stop() => _updates.StopDownload();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Skip() => _updates.Skip();

    // While it looks, the version on offer may change.
    private bool IsIdle() => !State.IsLooking;

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        if (!await _services.Folders.OpenFolderAsync(_updates.Folder))
        {
            _services.Actions.ReportFailure($"Could not open the folder. It is {_updates.Folder}.");
        }
    }

    /// <summary>The offered version's page on GitHub.</summary>
    [RelayCommand]
    private Task OpenPageAsync() => OpenAsync(State.Offer is { } offer ? UpdateAddresses.Page(offer.Version) : UpdateAddresses.Releases);

    [RelayCommand]
    private Task OpenVersionsAsync() => OpenAsync(UpdateAddresses.Releases);

    private async Task OpenAsync(Uri page)
    {
        if (!await _services.Launcher.OpenAsync(page))
        {
            _services.Actions.ReportFailure($"Could not open the browser. The page is {page}.");
        }
    }

    public void Dispose() => _updates.Changed -= OnChanged;

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _services.Time.LocalTimeZone);

    private void OnChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(_all);
        LookNowCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        SkipCommand.NotifyCanExecuteChanged();
    }
}
