using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>Writing a comment, and how it will look. The cross and Android's back close it and keep the text.</summary>
internal sealed partial class CommentView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly CommentPage _page;
    private readonly Border _header = new() { MaxWidth = Sizes.Reading };
    private readonly StackPanel _body = new() { MaxWidth = Sizes.Reading, Spacing = Sizes.IconGap, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Edge) };
    private readonly ScrollViewer _scroll;
    private readonly TextBox _box = Ui.Prose(Ui.Field("Your comment"));
    private readonly TextHighlights _people = new();
    private readonly Panel _field;
    private readonly SuggestionList _suggestions;
    private readonly BoxText _text;
    private bool _isPreview;
    private bool _wasOpened;

    private Control? _modes;

    // The least that the box and the list are given.
    private double _leastBox = Sizes.Writing;
    private double _leastList = 2 * Sizes.Touch;

    internal CommentView(Shell shell, PhoneSession session, CommentScreen screen)
    {
        _shell = shell;
        _session = session;
        _page = session.Comment(screen);
        if (screen.Field is not null)
        {
            _ = _box.Named(_page.Edit!.Words.Title["Edit ".Length..]);
        }

        _box.Text = _page.Text;
        _box.CaretIndex = _page.Text.Length;
        _text = new BoxText(_page.Text);
        _box.TextChanged += (_, _) => TakeText();
        _box.PropertyChanged += (_, e) =>
        {
            // Together with a change of the text it comes first, and the text is taken with where it is then.
            if (e.Property == TextBox.CaretIndexProperty && _box.Text == _page.Text)
            {
                _page.MoveTo(_box.CaretIndex);
            }
        };
        _box.AddHandler(KeyDownEvent, OnUndo, RoutingStrategies.Tunnel);
        _people.Target = _box;
        _people.Token(TextHighlights.FillProperty, "Mention.Highlight");
        _field = new Panel { Children = { _box, _people } };
        _suggestions = new SuggestionList(session, _page, Choose);
        Children.Add(_header);
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Children.Add(ScrollHandle.Over(_scroll).At(row: 1));
        SizeChanged += (_, _) => Shorten();
        _scroll.SizeChanged += (_, _) => FitBox();
        _body.SizeChanged += (_, _) => FitBox();
        _suggestions.LayoutUpdated += (_, _) => FitBox();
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
            if (_page.Edit is not null)
            {
                _ = OpenEditAsync();
                return;
            }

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
        _beneath.Clear();
        _header.Child = Part("header", [_page.Name, _page.IsOnPullRequest ? null : _session.WorkItem(_page.Screen.Id).Shown], Header);

        // Kept texts may be read after the screen is there, and a sent one is gone.
        if (_text.Gives(_box.Text ?? string.Empty, _page.Text))
        {
            // The box tells the page where its caret is, also on the way there.
            var caret = _page.Caret;
            _box.Text = _page.Text;
            (_box.CaretIndex, _box.SelectionStart, _box.SelectionEnd) = (caret, caret, caret);
            ShowCaret();
        }

        _box.IsReadOnly = _page.IsSending || !CanType;
        var unsure = _page.MayHaveBeenSent;
        List<Control> parts = [Part("title", [TitleWords], () => Ui.Text(TitleWords, colour: "Text.Secondary"))];

        // As long as it is not known whether it is there, that is what the screen is about.
        var isPreview = _isPreview && HasModes;
        parts.Add(Part("modes", [_isPreview, HasModes], () =>
        {
            // Hidden and not left out: the box must not change its place while someone types in it.
            var modes = Ui.Segments(["Write", "Preview"], _isPreview ? 1 : 0, i => Show(isPreview: i == 1));
            return _modes = modes;
        }));

        if (_page.Edit is { Stage: var stage })
        {
            if (_page.LooksAtTheirs && stage is EditOvertaken { Theirs: var theirs })
            {
                parts.AddRange(Theirs(theirs));
                Fill(_body, parts);
                Shorten();
                return;
            }

            if (Says(stage) is { } said)
            {
                parts.Add(said);
            }
        }

        // The box stays where it is under a preview, with its cursor and where it was scrolled to.
        _field.IsVisible = !isPreview && (CanType || _page.Text.Length > 0);
        parts.Add(_field);
        List<(int Start, int Length)> people = [.. _page.People.Select(p => (p.Start, p.Length)).Concat(_page.Images.Ranges).Order()];
        if (!people.SequenceEqual(_people.Ranges))
        {
            _people.Ranges = people;
        }

        // Everything else gives way to the list, the button too: a finger that misses a row sends nothing.
        if (_page.Suggestions.IsShown && !isPreview)
        {
            _suggestions.Draw();
            parts.Add(_suggestions);
            Fill(_body, parts);
            Shorten();
            return;
        }

        _suggestions.Clear();
        if (isPreview)
        {
            parts.Add(Part("preview", [_page.Sent, string.Join(' ', _page.Images.All.Where(i => i.Content is not null).Select(i => i.Kept.Id))], Preview));
        }
        else if (_page.ShowsImages && CanType)
        {
            AddImages(parts);
        }
        else if (_page.Images.Refusal is { } refusal)
        {
            // It was chosen for a comment that turned out not to take it.
            AddRefusal(refusal, parts);
        }

        // With one before it that may have been sent there is one box, which says both.
        if (_page.NotSent is { } problem && unsure is null)
        {
            parts.Add(Part("not sent", [problem, _page.CanGiveUpStored], () => Box(_page.Edit is null ? "Not sent" : "Not saved", problem.Text, "Failed", WayOut())));
        }

        if (_page.Waits is { } waits)
        {
            parts.Add(Part("waits", [waits], () => Ui.Small(waits, "Text.Secondary")));
        }

        if (unsure is not null)
        {
            parts.Add(Part("unsure", [unsure, _page.CanGiveUpStored], () => Box("It may have been sent", unsure, "Waiting", WayOut())));
            parts.Add(Part("look", [], () => Ui.Primary("Look in the discussion", Look)));
            if (_page.Waits is null)
            {
                parts.Add(Part("told again", [_page.Notified], () => Ui.Small($"If you send it again: {_page.Notified}")));
            }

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
            if (_page.Edit is { } edit)
            {
                AddEditEnd(edit, parts);
                if (!CanType || edit.Stage is EditOvertaken)
                {
                    AddRemove(edit, parts);
                    Fill(_body, parts);
                    Shorten();
                    return;
                }
            }

            if (_page.Waits is null)
            {
                parts.Add(Part("notified", [isPreview, _page.Notified], () => Ui.Small(isPreview || _page.Edit is not null ? _page.Notified : $"Markdown works. {_page.Notified}")));
            }

            if (_page.Edit is { Length: { } length } counted)
            {
                parts.Add(Part("length", [length, counted.TooLong], () => counted.TooLong is { } tooLong ? Alive(Ui.Small(tooLong, "Status.Failed.Foreground")) : Ui.Small(length)));
            }

            parts.Add(Part("send", [_page.IsSending, _page.CanSend], () => Ui.Primary(SendWords, Send, _page.CanSend)));
            if (_page.Edit is { } change)
            {
                AddRemove(change, parts);
            }
        }

        Fill(_body, parts);
        Shorten();
    }

    private void AddImages(List<Control> parts)
    {
        var images = _page.Images;
        foreach (var image in images.All)
        {
            parts.Add(Part($"image {image.Kept.Id}", [image, _page.IsSending], () => new ImageRow(image, _page.IsSending ? null : () => RemoveImage(image))));
        }

        if (images.Refusal is { } refusal)
        {
            AddRefusal(refusal, parts);
        }

        if (images.Missing is { } missing)
        {
            parts.Add(Part("missing", [missing], () => Ui.Small(missing, "Text.Secondary")));
        }

        // Before it is tapped: the button is off, and the row that is why may be out of sight.
        if (!images.IsAdding && images.Problem is { } problem)
        {
            parts.Add(Part("problem", [problem], () => Ui.Small(problem, "Text.Secondary")));
        }

        if (images.IsAdding)
        {
            // A photo that is only in the cloud can take long: it is said from the moment it was chosen, and can be called off.
            parts.Add(Part("adding", [], () =>
            {
                var words = Ui.Text("Making the image ready", colour: "Text.Secondary");
                words.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.IconGap };
                grid.Children.Add(words);
                grid.Children.Add(Ui.Secondary("Cancel", _page.CancelImages).Named("Cancel adding the image").At(column: 1));
                return grid;
            }));
            return;
        }

        if (!_page.TakesImages)
        {
            // What it has can still be removed: the line over the button says why it cannot be uploaded.
            return;
        }

        if (images.Full is { } full)
        {
            parts.Add(Part("full", [full], () => Ui.Small(full, "Text.Secondary")));
        }

        var isOn = _page.CanAddImage;
        parts.Add(Part("add image", [isOn], () =>
        {
            var add = Ui.Secondary("Add image", AddImage, isOn ? "Text.Primary" : "Text.Muted", "Icon.FileImage");
            add.IsEnabled = isOn;
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            return add;
        }));
    }

    // Said by a screen reader when it comes.
    private static TextBlock Alive(TextBlock words)
    {
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        return words;
    }

    private void AddRefusal(string refusal, List<Control> parts) =>
        parts.Add(Part("refusal", [refusal], () => Box("The image was not added", refusal, "Failed")));

    private void AddImage()
    {
        // The image goes where the cursor is, after the last word that was typed.
        TakeText();
        HideKeyboard();
        if (Host.Device.Files.ChooseImage(_page.Screen) is { } why)
        {
            Shell.Current?.Notice(why);
        }
    }

    private void RemoveImage(CommentImage image)
    {
        TakeText();
        _page.RemoveImage(image);
    }

    // On a short screen the open list and the line that is written have all of it. Hidden and not left out: the box keeps the keyboard.
    private void Shorten()
    {
        var hasList = _suggestions.Parent is not null;
        var isShort = hasList && Bounds.Height is > 0 and < Sizes.Short;
        _header.IsVisible = !isShort;
        foreach (var above in _body.Children.TakeWhile(c => c != _field))
        {
            above.IsVisible = !isShort && (above != _modes || HasModes);
        }

        (_leastBox, _leastList) = isShort ? (Sizes.Touch, Sizes.Touch) : (Sizes.Writing, 2 * Sizes.Touch);
        _box.MinHeight = _leastBox;
        FitBox();
    }

    private Control Header()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(Sizes.SmallGap) };
        grid.Children.Add(Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon, "Text.Primary"), _shell.Back, "Close, the text is kept"));
        var icon = _page.IsOnPullRequest ? Ui.Icon("Icon.PullRequest") : ItemRows.TypeIcon(_session.WorkItem(_page.Screen.Id));
        icon.Margin = new Thickness(Sizes.SmallGap, 0, Sizes.Gap, 0);
        grid.Children.Add(icon.At(column: 1));
        var name = Ui.Text(_page.Edit?.Words.Title ?? $"Comment on {_page.Name}", colour: "Text.Secondary", wrap: false);
        AutomationProperties.SetHeadingLevel(name, 1);
        grid.Children.Add(name.At(column: 2));
        return grid;
    }

    private void Show(bool isPreview)
    {
        _isPreview = isPreview;
        if (isPreview)
        {
            _page.Suggestions.Close();
            HideKeyboard();
        }

        Draw();
        if (!isPreview)
        {
            _box.Focus();
        }
    }

    // Nothing is asked of Azure DevOps for it: a picture is from the phone or a place, and only the people and items that are known have a name.
    private Border Preview()
    {
        var card = ThreadCard.Card(string.IsNullOrWhiteSpace(_page.Text)
            ? Ui.Text("Nothing is written yet.", colour: "Text.Muted")
            : ThreadCard.Markdown(_shell, _session, _page.Mentions, _page.Sent, _page.Pictures));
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
            _page.Write(text, _box.CaretIndex);
        }
    }

    // The page's text is in the box when this returns; the caret goes after what was chosen.
    private void Choose(MentionRow row)
    {
        TakeText();
        if (_page.Choose(row) is { } caret)
        {
            (_box.CaretIndex, _box.SelectionStart, _box.SelectionEnd) = (caret, caret, caret);
        }
    }

    // Of a keyboard with keys. What an undo brings back is told from what is typed only by its key.
    private void OnUndo(object? sender, KeyEventArgs e)
    {
        var keys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
        var isUndo = keys?.Undo.Exists(k => k.Matches(e)) == true;
        if (!isUndo && keys?.Redo.Exists(k => k.Matches(e)) != true)
        {
            return;
        }

        TakeText();
        _page.BeginUndo();
        if (isUndo)
        {
            _box.Undo();
        }
        else
        {
            _box.Redo();
        }

        TakeText();
        _page.EndUndo();
        e.Handled = true;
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
        if (_field.IsVisible && _scroll.Bounds.Height > 0)
        {
            // The list has what the least box leaves, and a row or two at least: the screen scrolls when even that is too much.
            var hasList = _suggestions.Parent is not null;
            var others = _body.DesiredSize.Height - _field.DesiredSize.Height - (hasList ? _suggestions.DesiredSize.Height : 0)
                - _beneath.Sum(b => b.DesiredSize.Height + _body.Spacing);
            var room = _scroll.Bounds.Height - others;
            var list = hasList ? Math.Min(_suggestions.Whole, Math.Max(_leastList, room - _leastBox)) : 0;
            if (hasList && (double.IsInfinity(_suggestions.MaxHeight) || Math.Abs(_suggestions.MaxHeight - list) >= 1))
            {
                _suggestions.MaxHeight = list;
            }

            var height = Math.Max(_leastBox, room - list);
            if (Math.Abs(_box.MaxHeight - height) >= 1 || double.IsInfinity(_box.MaxHeight))
            {
                _box.MaxHeight = height;
                ShowCaret();
            }
        }
    }

    // The line that is written, or an image's that was just put in, stays in sight when the box becomes lower: over the keyboard.
    private void ShowCaret() => Dispatcher.UIThread.Post(
        () =>
        {
            if (_box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is { } lines
                && lines.TextLayout.HitTestTextPosition(Math.Clamp(_box.CaretIndex, 0, _box.Text?.Length ?? 0)) is var caret)
            {
                lines.BringIntoView(caret.WithWidth(1));
            }
        },
        DispatcherPriority.Background);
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
    private readonly Screen _screen;

    /// <param name="approval">The approval whose answer was refused, which the browser can answer; null for another write.</param>
    /// <param name="needsCode">It was a vote, or another change that needs Change pull requests.</param>
    internal WriteRefusedView(Shell shell, ApprovalPage? approval = null, bool needsCode = false)
        : base(shell, WriteScopes.RefusedTitle)
    {
        _screen = approval is null ? new WriteRefusedSheet(needsCode) : new ApprovalRefusedSheet(approval.Id);
        var words = Ui.Column(Sizes.IconGap, Ui.Text(approval is null ? WriteScopes.Refused : WriteScopes.ApprovalRefused));
        foreach (var (before, scope) in needsCode ? [WriteScopes.ForPullRequests] : WriteScopes.Needed.Where(n => approval is null || n.Scope == WriteScopes.Approvals))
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
        var foot = Ui.Column(Sizes.Gap);
        if (Host.App.TokenPage is not null)
        {
            foot.Children.Add(open);
        }

        if (approval?.Address is { } address)
        {
            var browser = Ui.Secondary("Answer it in the browser", () =>
            {
                Close();
                shell.OpenInBrowser(address);
            });
            browser.HorizontalAlignment = HorizontalAlignment.Stretch;
            foot.Children.Add(browser);
        }

        foot.Children.Add(not);
        Foot.Child = Ui.Padded(foot, Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen == _screen;
}
