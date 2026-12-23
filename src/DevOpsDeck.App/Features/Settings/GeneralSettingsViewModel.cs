using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › General: the theme, the close button, what a completed pull request does, and the exact request in dialogs. Everything is saved at once.
/// </summary>
public sealed partial class GeneralSettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private bool _reading;

    public GeneralSettingsViewModel(AppServices services, INavigator navigator)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        Read();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme), nameof(IsDarkTheme), nameof(IsLightTheme))]
    public partial ThemePreference Theme { get; private set; }

    public bool IsSystemTheme => Theme == ThemePreference.System;

    public bool IsDarkTheme => Theme == ThemePreference.Dark;

    public bool IsLightTheme => Theme == ThemePreference.Light;

    /// <summary>What the close button does; never changed by notifications.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExitsOnClose), nameof(KeepsRunningInTray))]
    public partial CloseWindowAction CloseAction { get; private set; }

    public bool ExitsOnClose => CloseAction == CloseWindowAction.Exit;

    public bool KeepsRunningInTray => CloseAction == CloseWindowAction.KeepRunningInTray;

    /// <summary>Used when a pull request has no completion options of its own.</summary>
    [ObservableProperty]
    public partial bool DeleteSourceBranch { get; set; }

    /// <summary>Used when a pull request has no completion options of its own.</summary>
    [ObservableProperty]
    public partial bool CompleteWorkItems { get; set; }

    /// <summary>"Show technical details": the exact request in every confirm dialog.</summary>
    [ObservableProperty]
    public partial bool ShowTechnicalDetails { get; set; }

    [RelayCommand]
    public void SetTheme(ThemePreference preference)
    {
        ChangeTheme.Run(_services.Settings, _services.Theme, preference);
        Theme = preference;
    }

    /// <summary>Choosing the tray says in the app where the app will go.</summary>
    [RelayCommand]
    public void SetCloseAction(CloseWindowAction action)
    {
        CloseAction = action;
        if (_services.Settings.Current.WindowOptions.OnClose == action)
        {
            return;
        }

        _ = _services.Settings.Update(s => s with { Window = s.WindowOptions with { OnClose = action } });
        if (action == CloseWindowAction.KeepRunningInTray)
        {
            _services.Actions.ReportSuccess("Closing the window now keeps DevOpsDeck running: its icon is in the notification area. Exit is in its menu and in the palette.");
        }
    }

    [RelayCommand]
    public void OpenHelp() => HelpFeature.Show(_navigator, HelpTopics.GeneralSettingsId);

    /// <summary>Reads the settings again: another place changed one.</summary>
    public void Read()
    {
        var settings = _services.Settings.Current;
        _reading = true;
        try
        {
            Theme = _services.Theme.Current;
            CloseAction = settings.WindowOptions.OnClose;
            DeleteSourceBranch = settings.AutoCompleteOptions.DeleteSourceBranch;
            CompleteWorkItems = settings.AutoCompleteOptions.TransitionWorkItems;
            ShowTechnicalDetails = settings.ShowTechnicalDetails;
        }
        finally
        {
            _reading = false;
        }
    }

    partial void OnShowTechnicalDetailsChanged(bool value)
    {
        if (!_reading && _services.Settings.Current.ShowTechnicalDetails != value)
        {
            _ = _services.Settings.Update(s => s with { ShowTechnicalDetails = value });
        }
    }

    partial void OnDeleteSourceBranchChanged(bool value) => SaveAutoComplete();

    partial void OnCompleteWorkItemsChanged(bool value) => SaveAutoComplete();

    private void SaveAutoComplete()
    {
        var wanted = new AutoCompleteDefaults(DeleteSourceBranch, CompleteWorkItems);
        if (!_reading && _services.Settings.Current.AutoCompleteOptions != wanted)
        {
            _ = _services.Settings.Update(s => s with { AutoComplete = wanted });
        }
    }
}
