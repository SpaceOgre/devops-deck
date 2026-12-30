using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A pull request's file among its files: which it is, and the ways to the others.</summary>
internal sealed record FilePlace(int Index, int Count, Action? Previous, Action? Next, Action All);

/// <summary>What the bar over a file or a log shows.</summary>
/// <param name="Name">The file's or the step's name; its end is kept when it is cut.</param>
/// <param name="Spoken">What a screen reader says for it: the whole path.</param>
/// <param name="Under">The second line: the folder, or the run and the job.</param>
/// <param name="BackName">What a screen reader calls the way back.</param>
/// <param name="Title">The dots' sheet's title.</param>
/// <param name="ShareTitle">What a share calls it.</param>
/// <param name="Address">Its page in the browser, or null while it is not known.</param>
internal sealed record CodeBarState(string Name, string Spoken, string? Under, string BackName, string Title, string ShareTitle, Uri? Address)
{
    internal int? Added { get; init; }

    internal int? Removed { get; init; }

    /// <summary>Only a pull request's file has files beside it.</summary>
    internal FilePlace? Files { get; init; }

    /// <summary>Only a changed file has a next change and the whole file; chooses the latter. Null for the others.</summary>
    internal Action<bool>? ShowWhole { get; init; }

    internal bool IsWhole { get; init; }

    /// <summary>A changed file's viewed mark, or null where it has none.</summary>
    internal ViewedTool? Viewed { get; init; }
}

/// <summary>What the viewed mark does now, and whether it is on.</summary>
internal sealed record ViewedTool(string Name, bool IsViewed, Action Run);

/// <summary>
/// The bar of a file or a log: back, the name, the files, next change, whole file, wrap, find and the dots. In one row where
/// there is room (<see cref="CodeBarRules"/>), else the name above (<see cref="Top"/>) and the rest below
/// (<see cref="Bottom"/>). While something is looked for, the box takes the tools' place.
/// </summary>
internal sealed class CodeBar
{
    private readonly Shell _shell;
    private readonly CodeList _code;
    private readonly FindInFile _find;

    private readonly Grid _top = new() { Margin = new Thickness(Sizes.SmallGap, Sizes.SmallGap), MinHeight = Sizes.Touch };
    private readonly Grid _bottom = new() { Margin = new Thickness(Sizes.SmallGap, Sizes.SmallGap) };
    private readonly Button _back;
    private readonly TextBlock _name = Ui.Text(string.Empty, TextSize.Large, bold: true, wrap: false);
    private readonly TextBlock _added = Ui.Small(string.Empty, "Status.Succeeded.Foreground");
    private readonly TextBlock _removed = Ui.Small(string.Empty, "Status.Failed.Foreground");
    private readonly TextBlock _under = Ui.Text(string.Empty, TextSize.Small, "Text.Muted", wrap: false);
    private readonly Grid _words = new() { RowDefinitions = new RowDefinitions("Auto,Auto"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Sizes.SmallGap, 0) };
    private readonly Button _previous;
    private readonly Button _label;
    private readonly Button _next;
    private readonly Border _separator = new Border { Width = 1, Height = Sizes.BarIcon + Sizes.Gap, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center }.Token(Border.BackgroundProperty, "Border.Subtle");
    private readonly Button _change;
    private readonly Button _whole;
    private readonly Button _wrap;
    private readonly Button _search;
    private readonly Button _dots;
    private readonly Button _viewed;
    private readonly TextBlock _says = new() { Opacity = 0, Height = 0, IsHitTestVisible = false };

    private readonly Grid _finding = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
    private readonly TextBox _box;
    private readonly TextBlock _count = Ui.Small(string.Empty);
    private readonly Button _before;
    private readonly Button _after;

    private CodeBarState? _state;
    private CodeBarPlan _plan = new(false, [], []);
    private string _arranged = string.Empty;
    private int _moves;
    private bool _isHeld;

    internal CodeBar(Shell shell, CodeList code, FindInFile find, string findName = "Find in file")
    {
        _shell = shell;
        _code = code;
        _find = find;

        _back = IconButton(shell.Back);
        _previous = IconButton(() => _state?.Files?.Previous?.Invoke());
        _label = IconButton(() => _state?.Files?.All());
        _next = IconButton(() => _state?.Files?.Next?.Invoke());
        _change = IconButton(NextChange);
        _whole = IconButton(ToggleWhole);
        _wrap = IconButton(ToggleWrap);
        _search = IconButton(Begin);
        _dots = IconButton(OpenMenu);
        _viewed = IconButton(() => _state?.Viewed?.Run());
        _search.Named(findName);
        _dots.Named("More");

        // What tells one file from another is often at its end.
        _name.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        _under.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        AutomationProperties.SetHeadingLevel(_name, 1);
        var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        _added.Margin = new Thickness(0, 0, Sizes.SmallGap, 0);
        _removed.Margin = new Thickness(0, 0, Sizes.Gap, 0);
        facts.Children.AddRange([_added, _removed.At(column: 1), _under.At(column: 2)]);
        _words.Children.AddRange([_name, facts.At(row: 1)]);
        AutomationProperties.SetLiveSetting(_says, AutomationLiveSetting.Polite);

        _box = Ui.Filter(findName, find.Text, find.Type);
        _box.InnerRightContent = new Border { Child = _count, Padding = new Thickness(Sizes.SmallGap, 0, Sizes.Gap, 0) };
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                find.Move(1);
            }
        };
        AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
        _before = IconButton(() => find.Move(-1));
        _after = IconButton(() => find.Move(1));
        var close = IconButton(Stop);
        _before.Named("The one before");
        _after.Named("The next one");
        close.Named("Close the search");
        Paint(_before, "Icon.ChevronUp", "Text.Primary");
        Paint(_after, "Icon.ChevronDown", "Text.Primary");
        Paint(close, "Icon.Close", "Text.Secondary");
        _finding.Children.AddRange([_box, _before.At(column: 1), _after.At(column: 2), close.At(column: 3)]);

        Top = new Border { Child = new Panel { Children = { _top, _says } }, BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
        Bottom = new Border { Child = _bottom, BorderThickness = new Thickness(0, 1, 0, 0), IsVisible = false }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
        Top.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Draw();
            }
        };
    }

    internal Border Top { get; }

    internal Border Bottom { get; }

    /// <summary>Shows <paramref name="state"/> and what is found now, and goes to the place that is looked at when it is another.</summary>
    internal void Show(CodeBarState state)
    {
        _state = state;
        Draw();
        _code.Mark(_find.Lines);
        if (_moves != _find.Moves && _find.Target is { } target)
        {
            // Once its rows are laid out: a file that was just read has no height yet.
            _moves = _find.Moves;
            var place = _find.TargetPlace;
            Dispatcher.UIThread.Post(() => _code.Reveal(target, place), DispatcherPriority.Background);
        }
    }

    private void Draw()
    {
        if (_state is not { } state)
        {
            return;
        }

        var hasCode = _code.HasCode;
        var label = state.Files is { } place ? CodeBarWords.Files(place.Index, place.Count) : string.Empty;
        List<CodeTool> tools = [];
        if (state.Files is not null)
        {
            tools.Add(CodeTool.Files);
        }

        if (hasCode)
        {
            tools.AddRange(state.ShowWhole is null ? [CodeTool.Wrap, CodeTool.Find] : [CodeTool.NextChange, CodeTool.WholeFile, CodeTool.Wrap, CodeTool.Find]);
        }

        // Under the file it is a button of its own; in one row it would take the height that the one row saves.
        if (state.Viewed is not null && CodeBarRules.IsOneRow(Top.Bounds.Width))
        {
            tools.Add(CodeTool.Viewed);
        }

        _plan = CodeBarRules.Of(Top.Bounds.Width, PhoneType.Factor, Ui.NumberWidth(label) + Sizes.Gap, tools);
        Say(state, label);
        Arrange();
    }

    private void Say(CodeBarState state, string label)
    {
        _back.Named(state.BackName);
        Paint(_back, "Icon.Back", "Text.Primary");
        _name.Text = state.Name;
        AutomationProperties.SetName(_name, state.Spoken);
        _added.IsVisible = state.Added is not null;
        _removed.IsVisible = state.Removed is not null;
        _added.Text = $"+{state.Added}";
        _removed.Text = $"\u2212{state.Removed}";
        AutomationProperties.SetName(_added, $"{state.Added} lines added");
        AutomationProperties.SetName(_removed, $"{state.Removed} lines removed");
        _under.Text = state.Under;

        if (state.Files is { } files)
        {
            Enable(_previous, "Icon.ChevronLeft", files.Previous is not null);
            Enable(_next, "Icon.ChevronRight", files.Next is not null);
            _previous.Named("Previous file");
            _next.Named("Next file");
            var words = Ui.Text(label, TextSize.Number, "Text.Primary", wrap: false);
            words.HorizontalAlignment = HorizontalAlignment.Center;
            _label.Content = words;
            _label.Named(CodeBarWords.AllFiles(files.Index, files.Count));
        }

        if (state.Viewed is { } viewed)
        {
            Paint(_viewed, "Icon.Check", viewed.IsViewed ? "Text.Accent" : "Text.Primary", viewed.IsViewed);
            _viewed.Named(viewed.Name);
        }

        Enable(_change, "Icon.NextChange", _code.HasChanges);
        _change.Named("Next change");
        Paint(_whole, "Icon.WholeFile", state.IsWhole ? "Text.Accent" : "Text.Primary", state.IsWhole);
        _whole.Named(CodeBarWords.Switch("Whole file", state.IsWhole));
        Paint(_wrap, "Icon.Phone.Wrap", _code.Wraps ? "Text.Accent" : "Text.Primary", _code.Wraps);
        _wrap.Named(WrapWords);
        Paint(_search, "Icon.Search", "Text.Primary");
        Paint(_dots, "Icon.Phone.More", "Text.Primary");
        _dots.IsEnabled = state.Address is not null || _plan.UnderDots.Count > 0;

        _count.Text = _find.Count;
        _before.IsEnabled = _after.IsEnabled = _find.CanMove;
        _before.Opacity = _after.Opacity = _find.CanMove ? 1 : 0.4;
    }

    private string WrapWords => CodeBarWords.Switch("Wrap long lines", _code.Wraps);

    // Only when another set of things has to stand somewhere else: taking a box out and putting it back would close the keyboard.
    private void Arrange()
    {
        var arranged = $"{_plan.IsOneRow} {_find.IsOpen} {Top.Bounds.Width >= NameBesideFindFrom} {string.Join(' ', _plan.InRow)}";
        if (arranged == _arranged)
        {
            return;
        }

        _arranged = arranged;
        var hadFocus = _box.IsFocused;
        foreach (var grid in new[] { _top, _bottom })
        {
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
        }

        Add(_top, _back, GridLength.Auto);
        if (_find.IsOpen && _plan.IsOneRow)
        {
            // The name stays where the box still has room beside it.
            if (Top.Bounds.Width >= NameBesideFindFrom)
            {
                Add(_top, _words, new GridLength(CodeBarRules.Name + Sizes.Gap));
            }

            Add(_top, _finding, GridLength.Star);
        }
        else
        {
            Add(_top, _words, GridLength.Star);
            if (_plan.IsOneRow)
            {
                foreach (var tool in Controls(_plan.InRow))
                {
                    Add(_top, tool, GridLength.Auto);
                }
            }

            Add(_top, _dots, GridLength.Auto);
        }

        Bottom.IsVisible = !_plan.IsOneRow && (_find.IsOpen || _plan.InRow.Count > 0);
        if (!_plan.IsOneRow)
        {
            if (_find.IsOpen)
            {
                Add(_bottom, _finding, GridLength.Star);
            }
            else
            {
                // The files at the left as they are; the others share what is left.
                var isFiles = true;
                foreach (var tool in Controls(_plan.InRow))
                {
                    isFiles &= ReferenceEquals(tool, _previous) || ReferenceEquals(tool, _label) || ReferenceEquals(tool, _next) || ReferenceEquals(tool, _separator);
                    Add(_bottom, tool, isFiles ? GridLength.Auto : GridLength.Star);
                }
            }
        }

        if (hadFocus)
        {
            Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Background);
        }

        static void Add(Grid grid, Control control, GridLength width)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(width));
            Grid.SetColumn(control, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(control);
        }
    }

    // Back, the name and a box wide enough to type in beside its three buttons.
    private static double NameBesideFindFrom => (4 * Sizes.Touch) + CodeBarRules.Name + 180;

    private IEnumerable<Control> Controls(IReadOnlyList<CodeTool> tools)
    {
        foreach (var tool in tools)
        {
            switch (tool)
            {
                case CodeTool.Files:
                    yield return _previous;
                    yield return _label;
                    yield return _next;
                    if (tools.Count > 1)
                    {
                        yield return _separator;
                    }

                    break;
                case CodeTool.NextChange:
                    yield return _change;
                    break;
                case CodeTool.WholeFile:
                    yield return _whole;
                    break;
                case CodeTool.Wrap:
                    yield return _wrap;
                    break;
                case CodeTool.Find:
                    yield return _search;
                    break;
                case CodeTool.Viewed:
                    yield return _viewed;
                    break;
            }
        }
    }

    private void NextChange()
    {
        var beganOver = _code.NextChange();

        // Emptied first: the same words again would not be said.
        _says.Text = string.Empty;
        if (beganOver)
        {
            Dispatcher.UIThread.Post(() => _says.Text = "Back to the first change", DispatcherPriority.Background);
        }
    }

    private void ToggleWhole()
    {
        if (_state is { ShowWhole: { } show } state)
        {
            _code.KeepPlace(() => show(!state.IsWhole));
        }
    }

    private void ToggleWrap()
    {
        _code.Wraps = !_code.Wraps;
        Draw();
    }

    private void OpenMenu()
    {
        if (_state is not { } state)
        {
            return;
        }

        List<FileMenuItem> items = [];
        if (state.Address is { } address)
        {
            items.Add(new("Share the link", "Icon.Phone.Share", () =>
            {
                if (Host.Device.Texts.Share(state.ShareTitle, address.AbsoluteUri) is { } why)
                {
                    _shell.Notice(why);
                }
            }));
            items.Add(new("Open in the browser", "Icon.External", () => _shell.OpenInBrowser(address)));
        }

        foreach (var tool in _plan.UnderDots)
        {
            switch (tool)
            {
                case CodeTool.Wrap:
                    items.Add(new(WrapWords, "Icon.Phone.Wrap", ToggleWrap));
                    break;
                case CodeTool.NextChange when _code.HasChanges:
                    items.Add(new("Next change", "Icon.NextChange", NextChange));
                    break;
                case CodeTool.WholeFile:
                    items.Add(new(CodeBarWords.Switch("Whole file", state.IsWhole), "Icon.WholeFile", ToggleWhole));
                    break;
                case CodeTool.NextChange or CodeTool.Files or CodeTool.Find or CodeTool.Viewed:
                    break;
            }
        }

        _shell.Navigation.Push(new FileMenuSheet(new FileMenu(state.Title, items)));
    }

    private void Begin()
    {
        // The word that a search brought here is the one to go on with.
        _box.Text = _find.Text;
        _find.Open();
        Draw();
        Dispatcher.UIThread.Post(() =>
        {
            _box.Focus();
            _box.SelectAll();
        }, DispatcherPriority.Background);
    }

    private void Stop()
    {
        TopLevel.GetTopLevel(Top)?.FocusManager?.Focus(null);
        _find.Close();
        _box.Text = string.Empty;
        Draw();
    }

    // As large as a finger needs. Held, it says its name instead of doing its thing.
    private Button IconButton(Action run)
    {
        var button = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = default,
            Padding = default,
            MinHeight = Sizes.Touch,
            MinWidth = Sizes.Touch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        // Greyed is in the icon's colour: the theme's own grey box would stand out more than the buttons that work.
        button.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        button.AddHandler(InputElement.PointerPressedEvent, (_, _) => _isHeld = false, RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.HoldingEvent, (_, e) =>
        {
            if (e.HoldingState == HoldingState.Started && AutomationProperties.GetName(button) is { } name)
            {
                _isHeld = true;
                _shell.Notice(name);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        button.Click += (_, _) =>
        {
            if (!_isHeld)
            {
                run();
            }
        };
        return button;
    }

    private static void Enable(Button button, string icon, bool isEnabled)
    {
        button.IsEnabled = isEnabled;
        Paint(button, icon, isEnabled ? "Text.Primary" : "Text.Disabled");
    }

    // A switch that is on has a lit square behind it.
    private static void Paint(Button button, string icon, string colour, bool isLit = false)
    {
        var picture = Ui.Icon(icon, Sizes.BarIcon, colour);
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        var square = new Border { Child = picture, Width = Sizes.Lit, Height = Sizes.Lit, CornerRadius = new CornerRadius(Sizes.Radius) };
        button.Content = isLit ? square.Token(Border.BackgroundProperty, "Surface.Selected") : square;
    }
}
