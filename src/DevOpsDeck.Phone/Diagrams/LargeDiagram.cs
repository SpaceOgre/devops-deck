using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.Phone.Diagrams;

/// <summary>A part of the room, by its edges: where a button lies, or what is free of them.</summary>
public readonly record struct RoomArea(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    internal bool Overlaps(RoomArea other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
}

/// <summary>
/// A diagram opened large, under the person's fingers: where it is and how large. It begins with its words as large as the
/// text around it was, where the drawing begins, with its first part in sight. One finger moves it, two make it larger or smaller about themselves, and two taps go
/// between reading size and all of it. The place stays when the phone is turned.
/// <para>Buttons lie on it: one tap on the drawing hides them and one more shows them. All of it is shown, and the first
/// look is, in the part of the room that no button lies on, shown or hidden.</para>
/// </summary>
public sealed class LargeDiagram
{
    /// <summary>How far a finger may stray and still be a tap.</summary>
    private const double Stray = 8;

    /// <summary>How far in from the edge the first part's middle is at least, to count as in sight.</summary>
    private const double InSight = 24;

    /// <summary>How far the second tap may be from the first.</summary>
    private const double Near = 48;

    /// <summary>How long a second tap is waited for; then the first was one tap.</summary>
    public static readonly TimeSpan TapWait = TimeSpan.FromMilliseconds(300);

    private readonly DiagramZoom _zoom = new();

    // In the order they came down: the first two count.
    private readonly List<(long Id, DiagramPoint At)> _fingers = [];
    private (double Width, double Height)? _picture;
    private RoomArea _free;
    private bool _alwaysShowsButtons;
    private double _reading = 1;
    private DiagramPoint _down;
    private TimeSpan _downAt;
    private bool _isTap;
    private (DiagramPoint At, TimeSpan When)? _firstTap;

    /// <summary>Raised when it was moved, its size changed, or the buttons were shown or hidden.</summary>
    public event Action? Changed;

    /// <summary>How many times the picture's own size.</summary>
    public double Scale => _zoom.Scale;

    /// <summary>The picture's left edge in the room.</summary>
    public double X => _free.Left + _zoom.X;

    /// <summary>The picture's top edge in the room.</summary>
    public double Y => _free.Top + _zoom.Y;

    /// <summary>Whether all of it is shown.</summary>
    public bool IsWhole => _zoom.IsFitted;

    /// <summary>Whether the buttons are to be seen; they are when it opens.</summary>
    public bool AreButtonsShown { get; private set; } = true;

    /// <summary>A tap waits to see whether a second one follows (<see cref="Waited"/>).</summary>
    public bool IsTapPending => _firstTap is not null;

    /// <summary>A screen reader is on: the buttons are never hidden.</summary>
    public bool AlwaysShowsButtons
    {
        get => _alwaysShowsButtons;
        set
        {
            _alwaysShowsButtons = value;
            if (value && !AreButtonsShown)
            {
                AreButtonsShown = true;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Takes a picture and the room it is looked at in. The same diagram in another theme or room stays where it is.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="width">The room's width.</param>
    /// <param name="height">The room's height.</param>
    /// <param name="text">The size of the text around it, which its words get at first.</param>
    /// <param name="buttons">Where buttons lie on the room.</param>
    public void Take(DiagramPicture picture, double width, double height, double text, params IReadOnlyList<RoomArea> buttons)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(buttons);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var isNew = _picture is null;
        _picture = (picture.Width, picture.Height);
        _reading = text / DiagramCard.WordSize(picture);
        _free = FreeOf(picture, width, height, buttons);
        _zoom.Take(picture.Width, picture.Height, _free.Width, _free.Height);
        if (isNew)
        {
            ShowStart(picture.Start);
        }

        Changed?.Invoke();
    }

    /// <summary>Shows all of it.</summary>
    public void ShowAll() => Do(_zoom.Fit);

    /// <summary>One step larger, about the middle.</summary>
    public void Larger() => Do(() => _zoom.Zoom(DiagramZoom.Step));

    /// <summary>One step smaller, about the middle.</summary>
    public void Smaller() => Do(() => _zoom.Zoom(1 / DiagramZoom.Step));

    /// <summary>The time for a second tap is over.</summary>
    public void Waited()
    {
        // A finger that is down may be the second tap: it decides when it is lifted.
        if (_fingers.Count == 0 && _firstTap is not null)
        {
            _firstTap = null;
            Toggle();
        }
    }

    /// <summary>A finger came down.</summary>
    public void Pressed(long finger, double x, double y, TimeSpan when)
    {
        // Far from the first tap, or late: that one was a tap of its own. A second finger makes it none.
        if (_fingers.Count > 0)
        {
            _firstTap = null;
        }
        else if (_firstTap is { } first && (when - first.When > TapWait || Distance(first.At, new(x, y)) > Near))
        {
            _firstTap = null;
            Toggle();
        }

        _fingers.RemoveAll(f => f.Id == finger);
        _fingers.Add((finger, new(x, y)));
        _isTap = _fingers.Count == 1;
        (_down, _downAt) = (new(x, y), when);
    }

    /// <summary>A finger moved.</summary>
    public void Moved(long finger, double x, double y)
    {
        var index = _fingers.FindIndex(f => f.Id == finger);
        if (index is < 0 or > 1)
        {
            return;
        }

        var to = new DiagramPoint(x, y);
        if (_isTap && Distance(_down, to) <= Stray)
        {
            return;
        }

        (_isTap, _firstTap) = (false, null);
        var (before, apart) = Hold();
        _fingers[index] = (finger, to);
        var (after, apartNow) = Hold();
        Do(() =>
        {
            if (apart > 1 && apartNow > 1)
            {
                _zoom.ZoomAt(before.X - _free.Left, before.Y - _free.Top, apartNow / apart);
            }

            _zoom.Move(after.X - before.X, after.Y - before.Y);
        });
    }

    /// <summary>A finger was lifted.</summary>
    public void Released(long finger, TimeSpan when)
    {
        if (_fingers.RemoveAll(f => f.Id == finger) == 0 || !_isTap)
        {
            return;
        }

        _isTap = false;
        if (when - _downAt > TapWait)
        {
            _firstTap = null;
        }
        else if (_firstTap is { } first && _downAt - first.When <= TapWait && Distance(first.At, _down) <= Near)
        {
            _firstTap = null;
            Do(TapTwice);
        }
        else
        {
            _firstTap = (_down, when);
        }
    }

    /// <summary>Android took a finger for something of its own, as its back gesture.</summary>
    public void Lost(long finger)
    {
        if (_fingers.RemoveAll(f => f.Id == finger) > 0)
        {
            _isTap = false;
            _firstTap = null;
        }
    }

    private static double Distance(DiagramPoint a, DiagramPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    // Each side begins at its top or left edge, or the middle when it has room for all of it. Where the first part would
    // then be out of sight, it is put in the middle, as near as the drawing's edges let it.
    private void ShowStart(DiagramPoint start)
    {
        _zoom.Show(0, 0, _reading);
        var x = IsSeen(_zoom.X + (start.X * _zoom.Scale), _free.Width) ? 0 : start.X;
        var y = IsSeen(_zoom.Y + (start.Y * _zoom.Scale), _free.Height) ? 0 : start.Y;
        _zoom.Show(x, y, _reading);

        static bool IsSeen(double at, double room) => at >= 0 && at <= room - InSight;
    }

    private void Toggle()
    {
        if (!AlwaysShowsButtons)
        {
            AreButtonsShown = !AreButtonsShown;
            Changed?.Invoke();
        }
    }

    // Where the whole picture is largest without anything under a button: upright between the buttons above and those
    // below; on its side also between them left and right, or in any other free rectangle. In the middle when it can be.
    private static RoomArea FreeOf(DiagramPicture picture, double width, double height, IReadOnlyList<RoomArea> buttons)
    {
        var whole = new RoomArea(0, 0, width, height);
        if (buttons.Count == 0)
        {
            return whole;
        }

        if (width <= height)
        {
            var top = buttons.Where(b => b.Top + b.Bottom < height).Select(b => b.Bottom).Append(0).Max();
            var bottom = buttons.Where(b => b.Top + b.Bottom >= height).Select(b => b.Top).Append(height).Min();
            return top < bottom ? new(0, top, width, bottom) : whole;
        }

        double[] across = [0, width, .. buttons.SelectMany(b => new[] { b.Left, b.Right }).Where(x => x > 0 && x < width)];
        double[] down = [0, height, .. buttons.SelectMany(b => new[] { b.Top, b.Bottom }).Where(y => y > 0 && y < height)];
        var free = from left in across
                   from right in across
                   from top in down
                   from bottom in down
                   where left < right && top < bottom
                   let area = new RoomArea(left, top, right, bottom)
                   from candidate in new[] { area, Centred(area, width, height) }
                   where candidate.Width > 0 && candidate.Height > 0 && !buttons.Any(candidate.Overlaps)
                   select candidate;
        var zoom = new DiagramZoom();
        return free
            .OrderByDescending(a =>
            {
                zoom.Take(picture.Width, picture.Height, a.Width, a.Height);
                return Math.Round(zoom.Scale, 4);
            })
            .ThenBy(a => Math.Round(Distance(new((a.Left + a.Right) / 2, (a.Top + a.Bottom) / 2), new(width / 2, height / 2))))
            .ThenByDescending(a => a.Width * a.Height)
            .DefaultIfEmpty(whole)
            .First();
    }

    // The largest part of an area whose middle is the room's middle; empty when the area is all on one side of it.
    private static RoomArea Centred(RoomArea area, double width, double height)
    {
        var across = Math.Min((width / 2) - area.Left, area.Right - (width / 2));
        var down = Math.Min((height / 2) - area.Top, area.Bottom - (height / 2));
        return new((width / 2) - across, (height / 2) - down, (width / 2) + across, (height / 2) + down);
    }

    // The point the fingers hold, and how far apart they are: 0 for one.
    private (DiagramPoint At, double Apart) Hold() => _fingers is [var a, var b, ..]
        ? (new((a.At.X + b.At.X) / 2, (a.At.Y + b.At.Y) / 2), Distance(a.At, b.At))
        : (_fingers[0].At, 0);

    private void TapTwice()
    {
        if (_zoom.IsFitted)
        {
            _zoom.ZoomAt(_down.X - _free.Left, _down.Y - _free.Top, _reading / _zoom.Scale);
        }
        else
        {
            _zoom.Fit();
        }
    }

    private void Do(Action step)
    {
        if (_picture is null)
        {
            return;
        }

        step();
        Changed?.Invoke();
    }
}
