using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A row of the calendar under the pointer, with where it is in the calendar.</summary>
internal closed record HoveredRow(double Top, double Height);

/// <summary>A sprint's row.</summary>
internal sealed record HoveredSprint(CalendarSprint Sprint, double Top, double Height) : HoveredRow(Top, Height);

/// <summary>An environment's row.</summary>
internal sealed record HoveredEnvironment(CalendarEnvironment Environment, int Index, double Top, double Height) : HoveredRow(Top, Height);

/// <summary>
/// The table of the calendar's row under the pointer, its label too (<see cref="CalendarTables"/>): the app's tooltip,
/// with its look and delay, opened and placed by this. It opens under the whole calendar, so it covers no row and moves
/// nothing; where the window has no room there it goes above the calendar, and else under or over the row pointed at,
/// never on it. It stays while the pointer goes along a row or to another one (its words change), and goes when the
/// pointer leaves the calendar, on a key (Esc does only that), on the wheel, and when its row is gone after a read.
/// </summary>
internal sealed class ReleaseCalendarHover
{
    private readonly Control _host;
    private readonly ReleaseCalendarPanel _calendar;
    private readonly ToolTip _tip = new();
    private readonly DispatcherTimer _delay = new();
    private HoveredRow? _row;
    private TopLevel? _top;

    // The row whose table a key or the wheel put away: it stays away until the pointer is on another one.
    private (bool IsSprint, string Name, DateOnly First)? _dismissed;

    public ReleaseCalendarHover(Control host, ReleaseCalendarPanel calendar)
    {
        _host = host;
        _calendar = calendar;
        _tip[!TemplatedControl.PaddingProperty] = _tip.GetResourceObservable("Inset.CalendarTable").ToBinding();
        _tip[!Layoutable.MaxWidthProperty] = _tip.GetResourceObservable("Size.Calendar.Table.Max").ToBinding();
        // Never under the pointer as far as the calendar knows: a table placed over it for a moment must not close itself.
        _tip.IsHitTestVisible = false;
        ToolTip.SetTip(host, _tip);
        ToolTip.SetServiceEnabled(host, false);
        ToolTip.SetShouldUseOverlayLayer(host, true);
        _delay.Tick += (_, _) => Open();
        host.PointerMoved += (_, e) => Point(e.GetPosition(calendar).Y);
        host.PointerExited += (_, _) => Leave();
        host.PointerWheelChanged += (_, _) => Dismiss();
        host.DetachedFromVisualTree += (_, _) => Leave();
        host.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty && !host.IsVisible)
            {
                Leave();
            }
        };
        calendar.PropertyChanged += (_, e) =>
        {
            if (e.Property == ReleaseCalendarPanel.CalendarProperty)
            {
                ReadAgain();
            }
        };
        _tip.SizeChanged += (_, _) => Settle();
    }

    public bool IsOpen => ToolTip.GetIsOpen(_host);

    /// <summary>The open table, or null (for tests).</summary>
    internal CalendarTableBox? Table => IsOpen ? _tip.Content as CalendarTableBox : null;

    private static (bool IsSprint, string Name, DateOnly First) KeyOf(HoveredRow row) => row switch
    {
        HoveredSprint s => (true, s.Sprint.Sprint, s.Sprint.Parts.Count > 0 ? s.Sprint.Parts[0].First : default),
        HoveredEnvironment e => (false, e.Environment.Environment, default),
    };

    /// <summary>The pointer is this far from the calendar's top.</summary>
    internal void Point(double y)
    {
        // Between the rows (the line of dates, the space between the two kinds) what is shown stays.
        if (_calendar.RowAt(y) is not { } row || (_row is not null && KeyOf(row) == KeyOf(_row)))
        {
            return;
        }

        if (KeyOf(row) == _dismissed)
        {
            return;
        }

        _dismissed = null;
        _row = row;
        if (IsOpen)
        {
            Show(row);
            Dispatcher.UIThread.Post(Settle, DispatcherPriority.Loaded);
            return;
        }

        var delay = ToolTip.GetShowDelay(_host);
        _delay.Stop();
        if (delay <= 0)
        {
            Open();
            return;
        }

        _delay.Interval = TimeSpan.FromMilliseconds(delay);
        _delay.Start();
    }

    private void Open()
    {
        _delay.Stop();
        if (_row is not { } row || TopLevel.GetTopLevel(_host) is not { } top)
        {
            return;
        }

        Show(row);
        ToolTip.SetPlacement(_host, PlacementMode.BottomEdgeAlignedLeft);
        ToolTip.SetHorizontalOffset(_host, _calendar.TranslatePoint(default, _host)?.X ?? 0);
        ToolTip.SetVerticalOffset(_host, Gap);
        ToolTip.SetIsOpen(_host, true);
        _top = top;
        top.AddHandler(InputElement.KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        Dispatcher.UIThread.Post(Settle, DispatcherPriority.Loaded);
    }

    private void Show(HoveredRow row)
    {
        _tip.Content = row switch
        {
            HoveredSprint s => new CalendarTableBox(CalendarTables.Of(s.Sprint), null, null),
            HoveredEnvironment e => new CalendarTableBox(
                CalendarTables.Of(e.Environment, _calendar.ColourOf(e.Index)),
                _calendar.Environments is { } headers && e.Index < headers.Count ? headers[e.Index] : null,
                e.Environment.Note),
        };
    }

    private void Leave()
    {
        _dismissed = null;
        Close();
    }

    private void Dismiss()
    {
        var key = _row is null ? default((bool, string, DateOnly)?) : KeyOf(_row);
        Close();
        _dismissed = key;
    }

    private void Close()
    {
        _delay.Stop();
        _row = null;
        _top?.RemoveHandler(InputElement.KeyDownEvent, KeyPressed);
        _top = null;
        ToolTip.SetIsOpen(_host, false);
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
        {
            return;
        }

        e.Handled = e.Key == Key.Escape && IsOpen;
        Dismiss();
    }

    // The calendar was read again: the same row's new words, or nothing when the row is gone.
    private void ReadAgain()
    {
        var key = _row is null ? default((bool, string, DateOnly)?) : KeyOf(_row);
        if (key is null || _calendar.Rows().FirstOrDefault(r => KeyOf(r) == key) is not { } found)
        {
            Close();
            return;
        }

        _row = found;
        if (IsOpen)
        {
            Show(found);
        }
    }

    // Where the table goes, once it has its size: under the calendar, else above it, else under or over the row pointed at.
    // Where the window is too low for it on either side of the row, its oldest rows are left out until it fits. The
    // tooltip's own placements are used, from the rows and the labels together, with offsets.
    private void Settle()
    {
        if (!IsOpen || _row is not { } row || _top is not { } top || _host.TranslatePoint(default, top) is not { } host
            || _calendar.TranslatePoint(default, _host) is not { } calendar || _tip.Content is not CalendarTableBox box)
        {
            return;
        }

        var window = top.ClientSize.Height;
        var rowTop = calendar.Y + row.Top;
        var rowBottom = rowTop + row.Height;
        var room = Math.Max(host.Y + rowTop, window - host.Y - rowBottom) - Gap;
        var around = _tip.Padding.Top + _tip.Padding.Bottom + _tip.BorderThickness.Top + _tip.BorderThickness.Bottom;
        var width = Math.Max(0, _tip.Bounds.Width - _tip.Padding.Left - _tip.Padding.Right);
        double Height()
        {
            box.Measure(new Size(width, double.PositiveInfinity));
            return box.DesiredSize.Height + around;
        }

        var height = Height();
        while (height > room && box.LeaveOutOldest())
        {
            height = Height();
        }

        var (placement, offset) = host.Y + _host.Bounds.Height + Gap + height <= window ? (PlacementMode.BottomEdgeAlignedLeft, Gap)
            : host.Y - Gap - height >= 0 ? (PlacementMode.TopEdgeAlignedLeft, -Gap)
            : host.Y + rowBottom + Gap + height <= window ? (PlacementMode.BottomEdgeAlignedLeft, rowBottom + Gap - _host.Bounds.Height)
            : (PlacementMode.TopEdgeAlignedLeft, rowTop - Gap);
        ToolTip.SetPlacement(_host, placement);
        ToolTip.SetHorizontalOffset(_host, calendar.X);
        ToolTip.SetVerticalOffset(_host, offset);
    }

    private double Gap => _host.TryFindResource("Size.Calendar.Table.Gap", out var value) && value is double gap ? gap : 0;
}
