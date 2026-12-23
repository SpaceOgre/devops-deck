using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › Claude: where a prompt opens and the prompt texts. Kept on this computer only. A text is saved when its box
/// loses the keyboard.
/// </summary>
public sealed partial class ClaudeSettingsViewModel : ObservableObject
{
    private readonly SettingsStore _settings;

    public ClaudeSettingsViewModel(SettingsStore settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Texts =
        [
            Row(ClaudeKind.PullRequest, "Pull request"),
            Row(ClaudeKind.Comment, "Comment"),
            Row(ClaudeKind.FailedJob, "Failed job"),
            Row(ClaudeKind.Story, "Work item"),
            Row(ClaudeKind.Selection, "Selection"),
        ];
    }

    public bool UsesDesktop => Options.Route == ClaudeRoute.Desktop;

    public bool UsesTerminal => Options.Route == ClaudeRoute.Terminal;

    public bool UsesVsCode => Options.Route == ClaudeRoute.VsCode;

    /// <summary>The line under the choice: a warning while VS Code is chosen, else null.</summary>
    public string? RouteNote => UsesVsCode ? "Opens in the window you used last, which may be another repository" : null;

    /// <summary>The prompt texts, one row each.</summary>
    public IReadOnlyList<ClaudeTextRow> Texts { get; }

    /// <summary>The prompt text being edited, or null while none is open.</summary>
    public ClaudeTextRow? Editing => Texts.FirstOrDefault(t => t.IsEditing);

    private ClaudeSettings Options => _settings.Current.ClaudeOptions;

    [RelayCommand]
    public void UseRoute(ClaudeRoute route)
    {
        _settings.Update(s => s with { Claude = s.ClaudeOptions with { Route = route } });
        OnPropertyChanged(nameof(UsesDesktop));
        OnPropertyChanged(nameof(UsesTerminal));
        OnPropertyChanged(nameof(UsesVsCode));
        OnPropertyChanged(nameof(RouteNote));
    }

    /// <summary>Opens the text of <paramref name="kind"/> and closes the one open; the open one again closes it.</summary>
    [RelayCommand]
    public void Edit(ClaudeKind kind) => Open(Editing?.Kind == kind ? null : kind);

    /// <summary>Puts the app's own text back.</summary>
    [RelayCommand]
    public void Reset(ClaudeKind kind)
    {
        Save(kind, null);
        Texts.First(t => t.Kind == kind).Read(Options);
    }

    /// <summary><c>claude-route:desktop|terminal|vscode</c> and <c>claude-template:pull-request|comment|failed-job|story|selection</c>.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        const string route = "claude-route:";
        const string template = "claude-template:";
        if (name.StartsWith(route, StringComparison.OrdinalIgnoreCase)
            && Enum.TryParse<ClaudeRoute>(name[route.Length..], ignoreCase: true, out var chosen) && Enum.IsDefined(chosen))
        {
            UseRoute(chosen);
            return true;
        }

        if (name.StartsWith(template, StringComparison.OrdinalIgnoreCase)
            && Enum.TryParse<ClaudeKind>(name[template.Length..].Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var kind)
            && Enum.IsDefined(kind))
        {
            Open(kind);
            return true;
        }

        return false;
    }

    private ClaudeTextRow Row(ClaudeKind kind, string title) => new(kind, title, Options, text => Save(kind, text));

    private void Open(ClaudeKind? kind)
    {
        foreach (var row in Texts)
        {
            row.IsEditing = row.Kind == kind;
        }
    }

    private AppSettings Save(ClaudeKind kind, string? text) => _settings.Update(s => s with { Claude = s.ClaudeOptions.With(kind, text) });
}

/// <summary>One prompt text: the app's own or the user's, and its box while it is edited.</summary>
public sealed partial class ClaudeTextRow : ObservableObject
{
    private readonly Func<string, AppSettings> _save;
    private bool _reading;

    internal ClaudeTextRow(ClaudeKind kind, string title, ClaudeSettings options, Func<string, AppSettings> save)
    {
        (Kind, Title, _save) = (kind, title, save);
        Read(options);
    }

    public ClaudeKind Kind { get; }

    public string Title { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText), nameof(ButtonName))]
    public partial bool IsEditing { get; set; }

    /// <summary>Whether the text differs from the app's own (Reset then does something).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial bool IsChanged { get; private set; }

    [ObservableProperty]
    public partial string Template { get; set; } = string.Empty;

    public string? Note => IsChanged ? "changed" : null;

    public string ButtonText => IsEditing ? "Close" : "Edit";

    public string ButtonName => $"{ButtonText} the prompt text: {Title}";

    public string ResetName => $"Reset the prompt text: {Title}";

    public string EditorName => $"Prompt text: {Title}";

    internal void Read(ClaudeSettings options)
    {
        _reading = true;
        Template = options.Template(Kind);
        _reading = false;
        IsChanged = options.Changed(Kind) is not null;
    }

    partial void OnTemplateChanged(string value)
    {
        if (!_reading)
        {
            IsChanged = _save(value).ClaudeOptions.Changed(Kind) is not null;
        }
    }
}
