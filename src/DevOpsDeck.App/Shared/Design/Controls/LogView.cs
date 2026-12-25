using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.LogText;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>Where a log view starts when it is given a new log (not the same log read again).</summary>
public enum LogStart
{
    /// <summary>At the first line.</summary>
    Top,

    /// <summary>At the first <c>##[error]</c> line, else the top.</summary>
    FirstError,

    /// <summary>At the last line (a log still being written).</summary>
    End,
}

/// <summary>
/// A pipeline log: a toolbar (find box with its count and previous / next, Jump to first error, the times toggle, Copy
/// all, Open in browser, Refresh) above <see cref="LogLines"/>, which draws only the rows in view. Log text is plain text:
/// never Markdown or HTML, and nothing in it opens by itself. Ctrl+F (or F3) goes to the find box; Enter and Shift+Enter
/// there (or F3 and Shift+F3) go to the next and previous place, Esc back to the lines. A new <see cref="Document"/> with
/// the same <see cref="LogDocument.Key"/> is the same log read again: the view keeps its folds and its place, or its end
/// when it showed the end. Holds no view model logic.
/// </summary>
[TemplatePart("PART_Find", typeof(FindBox))]
[TemplatePart("PART_FirstError", typeof(Button))]
[TemplatePart("PART_Lines", typeof(LogLines))]
public sealed class LogView : TemplatedControl
{
    public static readonly StyledProperty<LogDocument?> DocumentProperty =
        AvaloniaProperty.Register<LogView, LogDocument?>(nameof(Document));

    public static readonly StyledProperty<bool> ShowTimesProperty =
        AvaloniaProperty.Register<LogView, bool>(nameof(ShowTimes), true, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<string?> SearchTextProperty =
        AvaloniaProperty.Register<LogView, string?>(nameof(SearchText), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<LogStart> StartProperty =
        AvaloniaProperty.Register<LogView, LogStart>(nameof(Start));

    public static readonly StyledProperty<ICommand?> CopyAllCommandProperty =
        AvaloniaProperty.Register<LogView, ICommand?>(nameof(CopyAllCommand));

    public static readonly StyledProperty<ICommand?> OpenCommandProperty =
        AvaloniaProperty.Register<LogView, ICommand?>(nameof(OpenCommand));

    public static readonly StyledProperty<ICommand?> RefreshCommandProperty =
        AvaloniaProperty.Register<LogView, ICommand?>(nameof(RefreshCommand));

    public static readonly DirectProperty<LogView, string> MatchTextProperty =
        AvaloniaProperty.RegisterDirect<LogView, string>(nameof(MatchText), v => v.MatchText);

    public static readonly DirectProperty<LogView, bool> HasErrorProperty =
        AvaloniaProperty.RegisterDirect<LogView, bool>(nameof(HasError), v => v.HasError);

    private FindBox? _find;
    private LogLines? _lines;
    private Button? _firstError;
    private LogOutline? _outline;
    private IReadOnlyList<LogMatch> _matches = [];
    private int _current = -1;
    private string _matchText = string.Empty;
    private bool _hasError;

    public LogDocument? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>Whether the compact times show before the lines (a toggle in the toolbar).</summary>
    public bool ShowTimes
    {
        get => GetValue(ShowTimesProperty);
        set => SetValue(ShowTimesProperty, value);
    }

    /// <summary>The find box's text.</summary>
    public string? SearchText
    {
        get => GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    /// <summary>Where a new log starts.</summary>
    public LogStart Start
    {
        get => GetValue(StartProperty);
        set => SetValue(StartProperty, value);
    }

    public ICommand? CopyAllCommand
    {
        get => GetValue(CopyAllCommandProperty);
        set => SetValue(CopyAllCommandProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    /// <summary>Reads the log again; the Refresh button shows only with one.</summary>
    public ICommand? RefreshCommand
    {
        get => GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    /// <summary>The count beside the find box (<c>3 of 12</c>).</summary>
    public string MatchText
    {
        get => _matchText;
        private set => SetAndRaise(MatchTextProperty, ref _matchText, value);
    }

    /// <summary>Whether the log has an error line (Jump to first error is enabled).</summary>
    public bool HasError
    {
        get => _hasError;
        private set => SetAndRaise(HasErrorProperty, ref _hasError, value);
    }

    /// <summary>The places the find box found, for tests.</summary>
    public IReadOnlyList<LogMatch> Matches => _matches;

    /// <summary>The current place's index among <see cref="Matches"/>, or -1.</summary>
    public int CurrentMatch => _current;

    /// <summary>The lines, once the template is applied.</summary>
    public LogLines? Lines => _lines;

    /// <summary>Whether text is selected in the lines (Ctrl+C copies it, not the subject's id).</summary>
    public bool HasTextSelection => _lines?.HasTextSelection == true;

    /// <summary>Puts the keyboard in the find box, its text selected.</summary>
    public void FocusFind()
    {
        _find?.FocusText();
    }

    /// <summary>Gives the keyboard to the lines (so PageUp, PageDown, Ctrl+C and Esc act on the log).</summary>
    public void FocusLines() => _lines?.Focus(NavigationMethod.Directional);

    /// <summary>Scrolls to the first error line (opening its group), if there is one.</summary>
    public void JumpToFirstError()
    {
        if (Document is { FirstError: >= 0 } document)
        {
            _lines?.ScrollToLine(document.FirstError);
        }
    }

    /// <summary>Goes to the next (or previous) place found, round.</summary>
    public void MoveMatch(int delta)
    {
        if (_matches.Count == 0)
        {
            return;
        }

        _current = _current < 0 ? (delta >= 0 ? FirstMatchInView() : _matches.Count - 1) : (_current + delta + _matches.Count) % _matches.Count;
        ShowCurrent();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_find is not null)
        {
            _find.NextRequested -= OnNext;
            _find.PreviousRequested -= OnPrevious;
            _find.Escaped -= OnFindEscaped;
        }

        _firstError?.Click -= OnFirstError;

        _find = e.NameScope.Find<FindBox>("PART_Find");
        _lines = e.NameScope.Find<LogLines>("PART_Lines");
        _firstError = e.NameScope.Find<Button>("PART_FirstError");

        if (_find is not null)
        {
            _find.NextRequested += OnNext;
            _find.PreviousRequested += OnPrevious;
            _find.Escaped += OnFindEscaped;
        }

        _firstError?.Click += OnFirstError;
        Show(Document, null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DocumentProperty)
        {
            Show(change.GetNewValue<LogDocument?>(), change.GetOldValue<LogDocument?>());
        }
        else if (change.Property == SearchTextProperty)
        {
            Search(keepPlace: false);
        }
        else if (change.Property == ShowTimesProperty)
        {
            _lines?.ShowTimes = ShowTimes;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.F, KeyModifiers.Control):
            case (Key.F3, KeyModifiers.None) when _matches.Count == 0:
                FocusFind();
                break;
            case (Key.F3, KeyModifiers.None):
                MoveMatch(1);
                break;
            case (Key.F3, KeyModifiers.Shift):
                MoveMatch(-1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Show(LogDocument? document, LogDocument? before)
    {
        if (_lines is null)
        {
            return;
        }

        _lines.ShowTimes = ShowTimes;
        if (document is null)
        {
            _outline = null;
            _lines.Outline = null;
            HasError = false;
            Search(keepPlace: false);
            return;
        }

        var sameLog = before is not null && before.Key == document.Key && _outline is not null;
        var wasAtEnd = sameLog && _lines.IsAtEnd;
        var offset = _lines.Offset;
        var outline = new LogOutline(document);
        if (sameLog)
        {
            outline.KeepFoldsOf(_outline!);
        }

        _outline = outline;
        _lines.Outline = outline;
        _lines.UpdateExtent();
        HasError = document.FirstError >= 0;
        Search(keepPlace: sameLog);
        if (sameLog)
        {
            if (wasAtEnd)
            {
                _lines.ScrollToEdge(end: true);
            }
            else
            {
                _lines.Offset = offset;
            }

            return;
        }

        switch (Start)
        {
            case LogStart.FirstError when document.FirstError >= 0:
                _lines.ScrollToLine(document.FirstError);
                break;
            case LogStart.End:
                _lines.ScrollToEdge(end: true);
                break;
            case LogStart.Top or LogStart.FirstError:
                _lines.ScrollToEdge(end: false);
                break;
        }
    }

    private void Search(bool keepPlace)
    {
        var document = _outline?.Document;
        var query = SearchText;
        _matches = document is null ? [] : LogSearch.Find(document, query);
        if (!keepPlace || _current >= _matches.Count)
        {
            _current = _matches.Count > 0 ? FirstMatchInView() : -1;
        }

        _lines?.SetMatches(_matches, _current);
        MatchText = LogSearch.CountText(_current, _matches.Count, !string.IsNullOrEmpty(query));
        if (!keepPlace && _current >= 0)
        {
            ShowCurrent();
        }
    }

    private int FirstMatchInView()
    {
        if (_lines is null || _outline is null || _matches.Count == 0)
        {
            return 0;
        }

        var (first, _) = _lines.VisibleRows;
        var fromLine = _outline.Rows.Count > 0 ? _outline.Rows[Math.Min(first, _outline.Rows.Count - 1)] : 0;
        for (var i = 0; i < _matches.Count; i++)
        {
            if (_matches[i].Line >= fromLine)
            {
                return i;
            }
        }

        return 0;
    }

    private void ShowCurrent()
    {
        if (_current < 0 || _current >= _matches.Count)
        {
            return;
        }

        var match = _matches[_current];
        _lines?.ScrollToLine(match.Line, match.Start, match.Length);
        _lines?.SetMatches(_matches, _current);
        MatchText = LogSearch.CountText(_current, _matches.Count, true);
    }

    private void OnPrevious(object? sender, EventArgs e) => MoveMatch(-1);

    private void OnNext(object? sender, EventArgs e) => MoveMatch(1);

    private void OnFindEscaped(object? sender, EventArgs e) => FocusLines();

    private void OnFirstError(object? sender, RoutedEventArgs e) => JumpToFirstError();
}
