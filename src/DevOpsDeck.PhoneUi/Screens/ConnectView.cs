using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Connecting: the address, a token and what it gives, project and team (<see cref="ConnectFlow"/>).</summary>
internal sealed class ConnectView : ScreenView
{
    private static readonly (string Scope, string For, bool IsNeeded)[] _scopes =
    [
        ("Code", "pull requests, changes and files", true),
        ("Work Items", "sprints, stories and tasks", true),
        ("Project and Team", "projects and teams", true),
        ("Build", "optional: pipelines, logs and approvals", false),
        ("Test Management", "optional: the failed tests of a run", false),
        ("Wiki", "optional: the wiki's pages and their search", false),
        ("Graph and Identity", "optional: pictures and mentioned people", false),
    ];

    private static readonly (string Scope, string For)[] _writeScopes =
    [
        (WriteScopes.WorkItems, "optional: to comment on work items and change their status or texts, instead of Read"),
        (WriteScopes.Threads, "optional: to comment on pull requests"),
        (WriteScopes.Approvals, "optional: to approve or reject deployments"),
    ];

    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly ConnectFlow _flow;
    private readonly Border _header = new() { MaxWidth = Sizes.Reading };
    private readonly StackPanel _body = new() { MaxWidth = Sizes.Reading };
    private readonly ScrollViewer _scroll;
    private readonly Border _footer = new() { MaxWidth = Sizes.Reading };
    private readonly TextBox _address = Ui.Field("Address of your organisation");
    private readonly TokenBox _token = new();
    private readonly TextBlock _pasted = Ui.Small(string.Empty);
    private ConnectStep? _drawn;
    private bool _isPasting;

    internal ConnectView(Shell shell, Phone.PhoneApp app, ConnectFlow flow)
    {
        _shell = shell;
        _app = app;
        _flow = flow;
        _address.Text = flow.Address;
        _address.PlaceholderText = "https://dev.azure.com/your-organisation";
        TextInputOptions.SetContentType(_address, TextInputContentType.Url);
        TextInputOptions.SetReturnKeyType(_address, TextInputReturnKeyType.Next);
        _address.KeyDown += (_, e) => OnEnter(e, () => _flow.UseAddress(_address.Text ?? string.Empty));
        TextInputOptions.SetReturnKeyType(_token, TextInputReturnKeyType.Done);
        _token.KeyDown += (_, e) => OnEnter(e, Check);
        _token.PastingFromClipboard += (_, e) =>
        {
            e.Handled = true;
            Paste();
        };
        _token.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !_isPasting)
            {
                Typed(e.OldValue as string, e.NewValue as string);
            }
        };
        _pasted.IsVisible = false;
        AutomationProperties.SetLiveSetting(_pasted, AutomationLiveSetting.Polite);

        Children.Add(_header);
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Children.Add(_scroll.At(row: 1));

        // The keyboard takes half of the screen after the field was tapped.
        _scroll.SizeChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_token.IsFocused)
            {
                _token.BringIntoView(new Rect(_token.Bounds.Size).Inflate(Sizes.Gap));
            }
        }, DispatcherPriority.Background);
        Children.Add(_footer.At(row: 2));
        app.Changed += Draw;
        Draw();
    }

    internal ConnectFlow Flow => _flow;

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => false;

    internal override void Closed()
    {
        _app.Changed -= Draw;
        _token.Text = string.Empty;
    }

    private static void OnEnter(KeyEventArgs e, Action run)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            run();
        }
    }

    // The keyboard goes, and what Azure DevOps says is seen.
    private void Check()
    {
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        _ = _flow.CheckAsync(_token.Text ?? string.Empty);
    }

    /// <summary>Takes the token from the clipboard and empties it: nothing else on the phone needs it there.</summary>
    private void Paste()
    {
        if (Host.Device.Texts.TakeFromClipboard() is { Length: > 0 } text)
        {
            _isPasting = true;
            _token.Text = text.Trim();
            _isPasting = false;
            _token.CaretIndex = _token.Text.Length;
            Say(PastedToken.Emptied);
        }
        else
        {
            Say(PastedToken.Nothing);
        }
    }

    // A keyboard's own suggestion of what was copied is no paste: it only puts much text here at once.
    private void Typed(string? before, string? after)
    {
        if (PastedToken.CameAtOnce(before, after))
        {
            Say(Host.Device.Texts.EmptyClipboardOf(after) ? PastedToken.EmptiedNotKeyboard : PastedToken.NotEmptied);
        }
        else if (string.IsNullOrEmpty(after))
        {
            _pasted.IsVisible = false;
        }
    }

    private void Say(string words)
    {
        _pasted.Text = words;
        _pasted.IsVisible = true;
    }

    private void Draw()
    {
        if (_drawn != _flow.Step)
        {
            _drawn = _flow.Step;
            _scroll.Offset = default;
            if (_flow.Step != ConnectStep.Token)
            {
                _token.Text = string.Empty;
                _pasted.IsVisible = false;
            }
        }

        _header.Child = Part("header", [_flow.Step, _flow.Report?.UserName, _app.CanGoBack], Header);
        if (!Host.Device.Texts.TakesToken && _flow.Step is ConnectStep.Address or ConnectStep.Token)
        {
            Fill(_body, Part("no token", [_flow.Reason, _app.CanGoBack], NoToken));
            _footer.Child = null;
            return;
        }

        switch (_flow.Step)
        {
            case ConnectStep.Address:
                Fill(_body, Part("address", [_flow.AddressProblem, _flow.Reason], Address));
                Footer("Next", () => _flow.UseAddress(_address.Text ?? string.Empty), true);
                break;
            case ConnectStep.Token:
                Fill(_body,
                    Part("token", [_flow.Reason, _flow.Organisation], Token),
                    Part("token trouble", [_flow.Trouble], () => _flow.Trouble is { } trouble ? Seen(TokenTrouble(trouble)) : new Border()));
                Footer(_flow.IsChecking ? "Checking" : "Check it", Check, !_flow.IsChecking);
                break;
            case ConnectStep.Ready:
                DrawReady(_flow.Report);
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    private void DrawReady(TokenReport? report)
    {
        List<Control> parts =
        [
            Part("ready trouble", [_flow.Trouble, report is null], () => _flow.Trouble is { } trouble ? ReadyTrouble(trouble) : new Border()),
            Part("parts", [report?.Parts, _flow.Trouble is null], () => Parts(report)),
        ];
        if (report is not null)
        {
            var offered = _flow.Offered;
            if (_flow.Choice == ProjectChoice.Add && offered.Count == 0)
            {
                Fill(_body, [.. parts, Part("no project", [], () => Line("The token sees no project that is not on this phone already."))]);
                Footer("Back", _app.Back, true);
                return;
            }

            parts.Add(Part("project", [string.Join('\n', offered.Select(p => p.Id)), report.Project], () =>
                Pick("Project", offered, report.Project, offered.Count > 0 ? "Choose a project" : "None", c => _ = _flow.ChooseAsync(c))));
            parts.Add(Part("team", [report.Teams, report.Team, report.Project, _flow.IsChecking], () =>
                Pick("Team", report.Teams, report.Team, report.Project is null ? "Choose the project first" : _flow.IsChecking ? "Reading" : "None", _flow.ChooseTeam)));
            if (_flow.Choice is null)
            {
                parts.Add(Part("protect", [_app.Settings.AskFingerprint], () =>
                    Ui.Column(0, Ui.Section("Protect the app"), Protection.Fingerprint(_shell, _app), new LockExplained(_shell, _app))));
            }
        }

        Fill(_body, parts);
        Footer(_flow.IsChecking ? "Reading" : _flow.Choice switch { ProjectChoice.Add => "Add it", ProjectChoice.Team => "Use this team", null => "Open DevOpsDeck" }, () => _ = _flow.FinishAsync(), _flow.CanFinish);
    }

    private Control Header()
    {
        var (name, step) = _flow.Step switch
        {
            ConnectStep.Address or ConnectStep.Token when !Host.Device.Texts.TakesToken => ("Not connected", (string?)null),
            ConnectStep.Address => ("Connect", "Step 1 of 3"),
            ConnectStep.Token => _flow.IsNewToken ? ("New token", "The old one stops being used") : ("Token", "Step 2 of 3"),
            ConnectStep.Ready => _flow.Choice switch
            {
                ProjectChoice.Add => ("Add a project", null),
                ProjectChoice.Team => ("Another team", null),
                null => ("Ready", _flow.IsNewToken ? null : (string?)"Step 3 of 3"),
            },
        };
        var title = Ui.Text(name, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var under = Ui.Wrapped();
        if (step is not null)
        {
            under.Children.Add(Ui.Small(step));
        }

        if (_flow.Report is { } report)
        {
            under.Children.Add(Ui.Small($"Signed in as {report.UserName}"));
        }

        var words = Ui.Padded(Ui.Column(2, title, under), _app.CanGoBack ? 0 : Sizes.IconGap);
        return _app.CanGoBack ? Ui.Column(0, Ui.BackButton(_app.Back), words) : words;
    }

    // In place of the address and the token where neither can be typed (<see cref="IPhoneTexts.TakesToken"/>).
    private Control NoToken()
    {
        var column = Ui.Column(Sizes.Gap, Ui.Text("This version only shows invented data, so there is no token to type."));
        if (_flow.Reason is { } reason)
        {
            column.Children.Add(Ui.Text(reason));
        }

        if (!_app.CanGoBack)
        {
            column.Children.Add(Ui.Small("Close the app and open it again to see the invented data."));
        }

        return Ui.Padded(column, Sizes.Edge);
    }

    private Control Address()
    {
        var column = Ui.Column(Sizes.Gap, Ui.Small("Address of your organisation", "Text.Secondary"), Free(_address));
        if (_flow.AddressProblem is { } problem)
        {
            var words = Ui.Text(problem, colour: "Status.Failed.Foreground");
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            column.Children.Add(words);
        }

        if (_flow.Reason is { } reason)
        {
            column.Children.Insert(0, Ui.Banner(reason, "Waiting"));
        }

        column.Children.Add(Ui.Small("Or paste any link to a pull request or a work item: the address is read from it."));
        if (_flow.Reason is not null)
        {
            // Something may still be on the phone, and Settings cannot be reached from here.
            return Ui.Column(Sizes.IconGap, Ui.Padded(column, Sizes.Edge), new DisconnectBlock(_app));
        }

        return Ui.Padded(column, Sizes.Edge);
    }

    private Control Token()
    {
        var column = Ui.Column(Sizes.IconGap);
        if (_flow.Reason is { } reason)
        {
            column.Children.Add(Ui.Text(reason));
        }

        column.Children.Add(Ui.Text($"Create one for the phone in {_flow.Organisation} and tick only these:"));
        foreach (var (scope, what, isNeeded) in _scopes)
        {
            var name = Ui.Text(string.Empty);
            name.Inlines!.Add($"{scope}: ");
            name.Inlines.Add(new Run("Read") { FontWeight = FontWeight.SemiBold });
            column.Children.Add(Ui.Beside(isNeeded ? Ui.StatusIcon(StatusKind.Succeeded) : Ui.Icon("Icon.Neutral", colour: "Text.Muted"), Ui.Column(2, name, Ui.Small(what))));
        }

        column.Children.Add(Ui.Text("Only if you want to comment, change work items or answer approvals from the phone:"));
        foreach (var (scope, what) in ScopesNow())
        {
            column.Children.Add(Ui.Beside(Ui.Icon("Icon.Neutral", colour: "Text.Muted"), Ui.Column(2, Ui.Text(scope), Ui.Small(what))));
        }

        var create = Ui.Secondary("Create it in the browser", () => _shell.OpenInBrowser(_flow.TokenPage!), icon: "Icon.External");
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        column.Children.Add(create);
        column.Children.Add(Ui.Small("Paste it here", "Text.Secondary"));
        var field = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        field.Children.Add(Free(_token));
        field.Children.Add(Ui.Flat(Ui.Text("Paste", colour: "Text.Accent"), Paste, "Paste the token").At(column: 1));
        column.Children.Add(field);
        column.Children.Add(Free(_pasted));
        column.Children.Add(Ui.Small($"{Host.Device.Texts.TokenKept} {WriteScopes.NotSeen} Of everything else, tick only Read."));
        if (_flow.Reason is not null)
        {
            // There is no way back to Settings, which has it otherwise.
            column.Children.Add(new DisconnectBlock(_app));
        }

        return Ui.Padded(column, Sizes.IconGap);
    }

    // What a switch in Settings needs is named only while that switch is on.
    private IEnumerable<(string Scope, string For)> ScopesNow()
    {
        foreach (var scope in _writeScopes)
        {
            yield return scope;
        }

        foreach (var need in StartNeeds.Of(_app.Session).ForToken(_app.Settings.Shown is { ChangePullRequests: true }, _app.Settings.Shown is { StartDeployments: true }))
        {
            yield return (need.Scope, need.For);
        }
    }

    // It is under the field, and at a large font size under the edge of the screen.
    private static Control Seen(Control banner)
    {
        Dispatcher.UIThread.Post(banner.BringIntoView, DispatcherPriority.Background);
        return banner;
    }

    private static Control TokenTrouble(Trouble trouble) =>
        Ui.Banner(trouble.Text, trouble.Kind == TroubleKind.TokenRefused ? "Failed" : "Waiting");

    // Without a report the token the phone has was asked, for another project: it can be asked again, or replaced.
    private Control ReadyTrouble(Trouble trouble) => _flow.Report is not null
        ? TokenTrouble(trouble)
        : trouble.Kind == TroubleKind.TokenRefused
            ? Ui.Banner(trouble.Text, "Failed", Ui.Secondary("Paste a new token", _app.PasteNewToken))
            : Ui.Banner(trouble.Text, "Waiting", Ui.Secondary("Try again", _flow.Again));

    private Control Parts(TokenReport? report)
    {
        if (report is null)
        {
            return _flow.Trouble is null ? Line("Asking Azure DevOps what the token gives") : new Border();
        }

        var column = Ui.Column(Sizes.IconGap);
        foreach (var part in report.Parts)
        {
            var (status, state) = part.State switch
            {
                PartState.Works => (StatusKind.Succeeded, "works"),
                PartState.Missing => (StatusKind.Failed, "missing"),
                PartState.Without => (StatusKind.Waiting, "not in this token"),
                PartState.Unknown => (StatusKind.Neutral, "not known"),
            };
            var words = Ui.Column(2, Ui.Text(part.Name).Named($"{part.Name}: {state}"));
            if (part.Detail is { } detail)
            {
                words.Children.Add(Ui.Small(detail));
            }

            column.Children.Add(Ui.Beside(Ui.StatusIcon(status), words));
        }

        return Ui.Padded(column, Sizes.IconGap);
    }

    private static Control Pick(string name, IReadOnlyList<Choice> choices, Choice? chosen, string none, Action<Choice> choose)
    {
        var box = Ui.Picker(name, choices, chosen, c => c.Name, choose);
        box.PlaceholderText = none;
        box.IsEnabled = choices.Count > 0;
        return Ui.Padded(Ui.Column(Sizes.Gap, Ui.Small(name, "Text.Secondary"), box), Sizes.Gap);
    }

    private void Footer(string text, Action run, bool isEnabled) => _footer.Child = Part("footer", [text, _flow.Step, isEnabled], () =>
        Ui.Padded(Ui.Primary(text, run, isEnabled), Sizes.Gap, Sizes.Edge));

    // A field that is drawn again keeps its text, so it leaves the panel it was in.
    private static T Free<T>(T control)
        where T : Control
    {
        (control.Parent as Panel)?.Children.Remove(control);
        return control;
    }
}
