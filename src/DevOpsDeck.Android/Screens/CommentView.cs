using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Writing a comment, and how it will look. The cross and Android's back close it and keep the text.</summary>
internal sealed class CommentView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly CommentPage _page;
    private readonly Border _header = new() { MaxWidth = Sizes.Reading };
    private readonly StackPanel _body = new() { MaxWidth = Sizes.Reading, Spacing = Sizes.IconGap, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Edge) };
    private readonly ScrollViewer _scroll;
    private readonly TextBox _box = Ui.Prose(Ui.Field("Your comment"));
    private readonly BoxText _text;
    private bool _isPreview;
    private bool _wasOpened;

    internal CommentView(Shell shell, PhoneSession session, CommentScreen screen)
    {
        _shell = shell;
        _session = session;
        _page = session.Comment(screen);
        _box.Text = _page.Text;
        _box.CaretIndex = _page.Text.Length;
        _text = new BoxText(_page.Text);
        _box.TextChanged += (_, _) => TakeText();
        Children.Add(_header);
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Children.Add(_scroll.At(row: 1));
        _scroll.SizeChanged += (_, _) => FitBox();
        _body.SizeChanged += (_, _) => FitBox();
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is CommentScreen comment && comment == _page.Screen;

    internal override void Opened()
    {
        Draw();
        if (!_wasOpened)
        {
            _wasOpened = true;
            if (_page is { MayHaveBeenSent: null, IsSending: false })
            {
                Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Background);
            }
        }

        _ = _page.OpenAsync();
    }

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        _header.Child = Part("header", [_page.Name, _page.IsOnPullRequest ? null : _session.WorkItem(_page.Screen.Id).Shown], Header);

        // Kept texts may be read after the screen is there, and a sent one is gone.
        if (_text.Gives(_box.Text ?? string.Empty, _page.Text))
        {
            _box.Text = _page.Text;
            _box.CaretIndex = _page.Text.Length;
        }

        _box.IsReadOnly = _page.IsSending;
        var unsure = _page.MayHaveBeenSent;
        List<Control> parts = [Part("title", [_page.Title], () => Ui.Text(_page.Title ?? string.Empty, colour: "Text.Secondary"))];

        // As long as it is not known whether it is there, that is what the screen is about.
        var isPreview = _isPreview && unsure is null;
        parts.Add(Part("modes", [_isPreview, unsure is null], () =>
        {
            // Hidden and not left out: the box must not change its place while someone types in it.
            var modes = Ui.Segments(["Write", "Preview"], _isPreview ? 1 : 0, i => Show(isPreview: i == 1));
            modes.IsVisible = unsure is null;
            return modes;
        }));

        // The box stays where it is under a preview, with its cursor and where it was scrolled to.
        _box.IsVisible = !isPreview;
        parts.Add(_box);
        if (isPreview)
        {
            parts.Add(Part("preview", [_page.Text], Preview));
        }

        // With one before it that may have been sent there is one box, which says both.
        if (_page.NotSent is { } problem && unsure is null)
        {
            parts.Add(Part("not sent", [problem, _page.CanGiveUpStored], () => Box("Not sent", problem.Text, "Failed", WayOut())));
        }

        if (_page.Waits is { } waits)
        {
            parts.Add(Part("waits", [waits], () => Ui.Small(waits, "Text.Secondary")));
        }

        if (unsure is not null)
        {
            parts.Add(Part("unsure", [unsure, _page.CanGiveUpStored], () => Box("It may have been sent", unsure, "Waiting", WayOut())));
            parts.Add(Part("look", [], () => Ui.Primary("Look in the discussion", Look)));
            parts.Add(Part("again", [_page.CanSend], () =>
            {
                var again = Ui.Secondary("Send again", Send, _page.CanSend ? "Text.Primary" : "Text.Muted");
                again.IsEnabled = _page.CanSend;
                again.HorizontalAlignment = HorizontalAlignment.Stretch;
                return again;
            }));
            parts.Add(Part("there", [], () =>
            {
                var there = Ui.Secondary("It is there, remove my text", Remove);
                there.HorizontalAlignment = HorizontalAlignment.Stretch;
                return there;
            }));
        }
        else
        {
            if (_page.Waits is null)
            {
                parts.Add(Part("notified", [isPreview, _page.Notified], () => Ui.Small(isPreview ? _page.Notified : $"Markdown works. {_page.Notified}")));
            }

            parts.Add(Part("send", [_page.IsSending, _page.CanSend], () => Ui.Primary(_page.IsSending ? "Sending" : "Comment", Send, _page.CanSend)));
        }

        Fill(_body, parts);
    }

    private Control Header()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(Sizes.SmallGap) };
        grid.Children.Add(Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon, "Text.Primary"), _shell.Back, "Close, the text is kept"));
        var icon = _page.IsOnPullRequest ? Ui.Icon("Icon.PullRequest") : ItemRows.TypeIcon(_session.WorkItem(_page.Screen.Id));
        icon.Margin = new Thickness(Sizes.SmallGap, 0, Sizes.Gap, 0);
        grid.Children.Add(icon.At(column: 1));
        var name = Ui.Text($"Comment on {_page.Name}", colour: "Text.Secondary", wrap: false);
        AutomationProperties.SetHeadingLevel(name, 1);
        grid.Children.Add(name.At(column: 2));
        return grid;
    }

    private void Show(bool isPreview)
    {
        _isPreview = isPreview;
        if (isPreview)
        {
            HideKeyboard();
        }

        Draw();
        if (!isPreview)
        {
            _box.Focus();
        }
    }

    // Nothing is asked of Azure DevOps for it: pictures are places, and only the people and items that are known have a name.
    private Border Preview()
    {
        var card = ThreadCard.Card(string.IsNullOrWhiteSpace(_page.Text)
            ? Ui.Text("Nothing is written yet.", colour: "Text.Muted")
            : ThreadCard.Markdown(_shell, _session, _page.Mentions, _page.Text, withPictures: false));
        card.Margin = default;
        card.MinHeight = Sizes.Writing;
        return card;
    }

    // What the person can do about it, besides trying again.
    private Button? WayOut() =>
        _page.NotSent is { Outcome: SendOutcome.TokenRefused } ? Ui.Secondary("Paste a new token", Host.App.PasteNewToken)
        : _page.CanGiveUpStored ? Ui.Secondary("Remove the stored texts", () => _ = _page.GiveUpStoredAsync())
        : null;

    // Said by a screen reader when it comes: the person waits for it.
    private static Border Box(string title, string text, string tone, Control? action = null)
    {
        var words = Ui.Column(Sizes.SmallGap, Ui.Text(title, bold: true), Ui.Text(text));
        if (action is not null)
        {
            words.Children.Add(action);
        }

        foreach (var line in words.Children.OfType<TextBlock>())
        {
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(Sizes.Radius),
            ClipToBounds = true,
            Child = new Border { Child = words, Padding = new Thickness(Sizes.IconGap), BorderThickness = new Thickness(Sizes.BoxEdge, 0, 0, 0) }
                .Token(Border.BorderBrushProperty, $"Status.{tone}.Foreground"),
        }.Token(Border.BackgroundProperty, "Surface.Raised");
    }

    private void Send()
    {
        HideKeyboard();

        // The box says a little later that its text changed: a word the keyboard has only just let go is sent too.
        TakeText();
        _ = _page.SendAsync();
    }

    private void TakeText()
    {
        var text = _box.Text ?? string.Empty;
        if (_text.Took(text))
        {
            _page.Write(text);
        }
    }

    private void Look() => _ = Host.App.LookAsync(_page);

    private void Remove()
    {
        HideKeyboard();
        _page.Remove();
        _shell.Back();
    }

    private void HideKeyboard() => TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);

    // As high as leaves the button in sight, also over the keyboard: a long text scrolls in the box.
    private void FitBox()
    {
        if (_box.IsVisible && _scroll.Bounds.Height > 0)
        {
            var others = _body.DesiredSize.Height - _box.DesiredSize.Height;
            var height = Math.Max(Sizes.Writing, _scroll.Bounds.Height - others);
            if (Math.Abs(_box.MaxHeight - height) >= 1 || double.IsInfinity(_box.MaxHeight))
            {
                _box.MaxHeight = height;
            }
        }
    }
}

/// <summary>The field at the bottom of an item's comments that opens the screen to write one.</summary>
internal static class CommentField
{
    internal static Control Build(Shell shell, CommentScreen screen, CommentEntry entry)
    {
        var shape = new Border
        {
            Child = Ui.Text(entry.Text, colour: entry.Kept is null ? "Text.Muted" : "Text.Primary", wrap: false),
            Padding = new Thickness(Sizes.Edge, Sizes.IconGap),
            MinHeight = Sizes.Touch,
            CornerRadius = new CornerRadius(Sizes.Touch / 2),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, "Border.Strong").Token(Border.BackgroundProperty, "Surface.Panel");
        var button = Ui.Flat(shape, () => shell.Navigation.Push(screen), entry.Name);
        button.Padding = default;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MaxWidth = Sizes.Reading;
        Control field = button;
        if (entry.Looking is { } looking)
        {
            // Under the list and not in it: in sight wherever it is scrolled to.
            var line = Ui.Small(looking, "Text.Secondary");
            line.MaxWidth = Sizes.Reading;
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
            field = Ui.Column(Sizes.Gap, line, button);
        }

        return new Border { Child = field, Padding = new Thickness(Sizes.IconGap, Sizes.Gap), BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }
}

/// <summary>A write was refused: what the token needs, and the page where it is changed.</summary>
internal sealed class WriteRefusedView : SheetView
{
    internal WriteRefusedView(Shell shell)
        : base(shell, WriteScopes.RefusedTitle)
    {
        var words = Ui.Column(Sizes.IconGap, Ui.Text(WriteScopes.Refused));
        foreach (var (before, scope) in WriteScopes.Needed)
        {
            var line = Ui.Text(string.Empty);
            line.Inlines!.Add($"{before} ");
            line.Inlines.Add(new Avalonia.Controls.Documents.Run(scope) { FontWeight = FontWeight.SemiBold });
            line.Inlines.Add(" on the token.");
            words.Children.Add(line);
        }

        Fill(Rows, Ui.Padded(words, Sizes.Gap));
        var not = Ui.Secondary("Not now", Close);
        not.HorizontalAlignment = HorizontalAlignment.Stretch;
        var open = Ui.Primary("Open my tokens in the browser", () =>
        {
            Close();
            shell.OpenInBrowser(Host.App.TokenPage!);
        });
        Foot.Child = Ui.Padded(Host.App.TokenPage is null ? not : Ui.Column(Sizes.Gap, open, not), Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen is WriteRefusedSheet;
}
