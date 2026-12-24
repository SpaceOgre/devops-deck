using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// Under a file, a pull request's as a repository's: Find in file and Wrap, or while finding the box, how many there are
/// and the way to the next one.
/// </summary>
internal sealed class CodeTools : Border
{
    private readonly CodeList _code;
    private readonly FindInFile _find;
    private readonly Grid _tools = new() { ColumnDefinitions = new ColumnDefinitions("*,*") };
    private readonly Grid _finding = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(Sizes.Gap, Sizes.SmallGap, 0, Sizes.SmallGap) };
    private readonly TextBox _box;
    private readonly TextBlock _count = Ui.Small(string.Empty);
    private readonly Button _before;
    private readonly Button _next;
    private int _moves;

    internal CodeTools(CodeList code, FindInFile find, string name = "Find in file")
    {
        _code = code;
        _find = find;
        _box = Ui.Filter(name, find.Text, find.Type);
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
        _before = Ui.Flat(Ui.Icon("Icon.ChevronUp", Sizes.BarIcon, "Text.Primary"), () => find.Move(-1), "The one before");
        _next = Ui.Flat(Ui.Icon("Icon.ChevronDown", Sizes.BarIcon, "Text.Primary"), () => find.Move(1), "The next one");
        _finding.Children.Add(_box);
        _finding.Children.Add(_before.At(column: 1));
        _finding.Children.Add(_next.At(column: 2));
        _finding.Children.Add(Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon), Stop, "Close the search").At(column: 3));

        _tools.Children.Add(Tool(name, "Icon.Search", "Text.Secondary", Begin));
        DrawWrap();
        Child = new Panel { Children = { _tools, _finding } };
        BorderThickness = new Thickness(0, 1, 0, 0);
        this.Token(BorderBrushProperty, "Border.Subtle").Token(BackgroundProperty, "Surface.Raised");
        Follow();
    }

    /// <summary>Shows what is found now, and goes to the place that is looked at when it is another.</summary>
    internal void Follow()
    {
        _tools.IsVisible = !_find.IsOpen;
        _finding.IsVisible = _find.IsOpen;
        _count.Text = _find.Count;
        _before.IsEnabled = _next.IsEnabled = _find.CanMove;
        _before.Opacity = _next.Opacity = _find.CanMove ? 1 : 0.4;
        _code.Mark(_find.Lines);
        if (_moves != _find.Moves && _find.Target is { } target)
        {
            // Once its rows are laid out: a file that was just read has no height yet.
            _moves = _find.Moves;
            var place = _find.TargetPlace;
            Dispatcher.UIThread.Post(() => _code.Reveal(target, place), DispatcherPriority.Background);
        }
    }

    private void Begin()
    {
        // The word that a search brought here is the one to go on with.
        _box.Text = _find.Text;
        _find.Open();
        Follow();
        Dispatcher.UIThread.Post(() =>
        {
            _box.Focus();
            _box.SelectAll();
        }, DispatcherPriority.Background);
    }

    private void Stop()
    {
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        _find.Close();
        _box.Text = string.Empty;
        Follow();
    }

    private void DrawWrap()
    {
        var wrap = Tool("Wrap", _code.Wraps ? "Icon.Check" : "Icon.Phone.Wrap", _code.Wraps ? "Text.Accent" : "Text.Secondary", () =>
        {
            _code.Wraps = !_code.Wraps;
            DrawWrap();
        }).Named($"Wrap long lines, {(_code.Wraps ? "on" : "off")}").At(column: 1);
        if (_tools.Children.Count > 1)
        {
            _tools.Children[1] = wrap;
        }
        else
        {
            _tools.Children.Add(wrap);
        }
    }

    private static Button Tool(string name, string icon, string colour, Action run)
    {
        var button = Ui.Flat(Ui.Row(Sizes.Gap, Ui.Icon(icon, colour: colour), Ui.Small(name, colour)), run, name);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }
}
