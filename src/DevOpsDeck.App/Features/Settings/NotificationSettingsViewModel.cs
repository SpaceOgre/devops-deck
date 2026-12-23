using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Notifications: the master switch with what is missing for them to arrive, what they say, a switch per kind
/// and the test notification. Everything is saved at once.
/// </summary>
public sealed partial class NotificationSettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly NotificationService? _notifications;
    private bool _reading;

    /// <param name="services">The app's services.</param>
    /// <param name="navigator">Opens Help beside.</param>
    /// <param name="notifications">Null where there is none (tests).</param>
    public NotificationSettingsViewModel(AppServices services, INavigator navigator, NotificationService? notifications)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _notifications = notifications;
        Kinds = [.. NotificationKinds.All.Select(k => new NotificationKindRow(k, Save))];
        Read();
        notifications?.StatusChanged += OnStatusChanged;
    }

    /// <summary>Whether there is a notification service (not in tests of the page alone).</summary>
    public bool IsAvailable => _notifications is not null;

    /// <summary>"Notify me": the master switch, off until turned on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindsNote))]
    public partial bool IsOn { get; set; }

    /// <summary>Why the kinds' switches cannot be changed, once over all of them; null while they can.</summary>
    public string? KindsNote => IsOn ? null : "Turn on Notify me first to change these.";

    /// <summary>One switch per kind.</summary>
    public ObservableCollection<NotificationKindRow> Kinds { get; }

    /// <summary>Titles (the default), or only ids.</summary>
    [ObservableProperty]
    public partial bool ShowsTitles { get; set; }

    /// <summary>The line under "Notify me": what keeps notifications from arriving, else when they arrive.</summary>
    public string Status => Problem ?? (_services.Settings.Current.WindowOptions.OnClose == CloseWindowAction.KeepRunningInTray
        ? NotificationService.WhenTheyArriveInTray
        : NotificationService.WhenTheyArrive);

    public bool HasProblem => Problem is not null;

    /// <summary>Whether "Remove the registration" shows (Windows, outside fixture mode).</summary>
    public bool CanRemoveRegistration => RemoveNotificationRegistration.Check(_notifications).CanRun;

    private string? Problem => _notifications is null ? "Not available here." : _notifications.StatusProblem;

    /// <summary>
    /// Sends an invented sample through the service to the notifier (a real toast on Windows), then says in the app what
    /// happened: shown, or why not (what Windows says).
    /// </summary>
    [RelayCommand]
    public void SendTest()
    {
        if (_notifications is null)
        {
            return;
        }

        var status = _notifications.SendTest();
        _services.Actions.ReportSuccess(status.ShowsNative
            ? "Sent a test notification. It is in the notification centre too."
            : $"Test notification sent, but it may not show: {status.Text}");
    }

    /// <summary>Removes the registration with Windows, after the confirmation (see <see cref="RemoveNotificationRegistration"/>).</summary>
    [RelayCommand]
    public async Task RemoveRegistrationAsync()
    {
        if (_notifications is not null && CanRemoveRegistration)
        {
            await _services.Actions.RunAsync(RemoveNotificationRegistration.Create(_notifications));
        }
    }

    [RelayCommand]
    public void OpenHelp() => HelpFeature.Show(_navigator, HelpTopics.NotificationsId);

    /// <summary>
    /// The page is shown: what Windows says can have changed while the app runs (the user turned DevOpsDeck off in Windows
    /// Settings), so it is read again.
    /// </summary>
    public void OnShown() => _notifications?.RefreshStatus();

    /// <summary>Reads the settings again: another place changed one.</summary>
    public void Read()
    {
        var options = _services.Settings.Current.NotificationOptions;
        _reading = true;
        try
        {
            IsOn = options.Enabled;
            ShowsTitles = options.Text == NotificationTextMode.Titles;
            foreach (var row in Kinds)
            {
                row.IsOn = options.KindOptions.IsOn(row.Kind);
                row.IsAvailable = options.Enabled;
            }
        }
        finally
        {
            _reading = false;
        }

        ShowStatus();
    }

    public void Dispose() => _notifications?.StatusChanged -= OnStatusChanged;

    /// <summary>The status may have changed (the connection too decides it).</summary>
    public void ShowStatus()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasProblem));
    }

    partial void OnIsOnChanged(bool value)
    {
        foreach (var row in Kinds)
        {
            row.IsAvailable = value;
        }

        Save();
    }

    partial void OnShowsTitlesChanged(bool value) => Save();

    private void OnStatusChanged(object? sender, EventArgs e) => ShowStatus();

    private void Save()
    {
        if (_reading)
        {
            return;
        }

        var kinds = Kinds.Aggregate(NotificationKindSettings.Default, (k, row) => k.With(row.Kind, row.IsOn));
        var wanted = new NotificationSettings(IsOn, kinds, ShowsTitles ? NotificationTextMode.Titles : NotificationTextMode.IdsOnly);
        var current = _services.Settings.Current.NotificationOptions;
        if (current.Enabled != wanted.Enabled || current.Text != wanted.Text || current.KindOptions != wanted.KindOptions)
        {
            _ = _services.Settings.Update(s => s with { Notifications = wanted });
        }
    }
}

/// <summary>One kind's switch. Exactly when it fires is in Help (<see cref="NotificationKinds.WhenItFires"/>).</summary>
public sealed partial class NotificationKindRow(NotificationKind kind, Action changed) : ObservableObject
{
    public NotificationKind Kind { get; } = kind;

    public string Title => NotificationKinds.Title(Kind);

    /// <summary>Whether the kind is on (its own switch; the master switch decides whether it counts).</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>Whether the switch can be changed: the master switch is on.</summary>
    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    /// <summary>When it fires, in one short line.</summary>
    public string Description => NotificationKinds.InShort(Kind);

    partial void OnIsOnChanged(bool value) => changed();
}
