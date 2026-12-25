using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.Phone.Diagrams;

/// <summary>
/// A diagram opened large, under the person's fingers: where it is and how large. It begins with its words as large as the
/// text around it was, at its first part. One finger moves it, two make it larger or smaller about themselves, and two taps go
/// between reading size and all of it. The place stays when the phone is turned.
/// </summary>
public sealed class LargeDiagram
{
    /// <summary>How far a finger may stray and still be a tap.</summary>
    private const double Stray = 8;

    /// <summary>How far the second tap may be from the first.</summary>
    private const double Near = 48;

    private static readonly TimeSpan _tap = TimeSpan.FromMilliseconds(300);

    private readonly DiagramZoom _zoom = new();

    // In the order they came down: the first two count.
    private readonly List<(long Id, DiagramPoint At)> _fingers = [];
    private (double Width, double Height)? _picture;
    private double _reading = 1;
    private DiagramPoint _down;
    private TimeSpan _downAt;
    private bool _isTap;
    private (DiagramPoint At, TimeSpan When)? _firstTap;

    /// <summary>Raised when it was moved or its size changed.</summary>
    public event Action? Changed;

    /// <summary>How many times the picture's own size.</summary>
    public double Scale => _zoom.Scale;

    /// <summary>The picture's left edge in the room.</summary>
    public double X => _zoom.X;

    /// <summary>The picture's top edge in the room.</summary>
    public double Y => _zoom.Y;

    /// <summary>Whether all of it is shown.</summary>
    public bool IsWhole => _zoom.IsFitted;

    /// <summary>Takes a picture and the room it is looked at in. The same diagram in another theme or room stays where it is.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="width">The room's width.</param>
    /// <param name="height">The room's height.</param>
    /// <param name="text">The size of the text around it, which its words get at first.</param>
    public void Take(DiagramPicture picture, double width, double height, double text)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var isNew = _picture is null;
        _picture = (picture.Width, picture.Height);
        _reading = text / DiagramCard.WordSize(picture);
        _zoom.Take(picture.Width, picture.Height, width, height);
        if (isNew)
        {
            _zoom.Show(picture.Start.X, picture.Start.Y, _reading);
        }

        Changed?.Invoke();
    }

    /// <summary>Shows all of it.</summary>
    public void ShowAll() => Do(_zoom.Fit);

    /// <summary>One step larger, about the middle.</summary>
    public void Larger() => Do(() => _zoom.Zoom(DiagramZoom.Step));

    /// <summary>One step smaller, about the middle.</summary>
    public void Smaller() => Do(() => _zoom.Zoom(1 / DiagramZoom.Step));

    /// <summary>A finger came down.</summary>
    public void Pressed(long finger, double x, double y, TimeSpan when)
    {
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

        _isTap = false;
        var (before, apart) = Hold();
        _fingers[index] = (finger, to);
        var (after, apartNow) = Hold();
        Do(() =>
        {
            if (apart > 1 && apartNow > 1)
            {
                _zoom.ZoomAt(before.X, before.Y, apartNow / apart);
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
        if (when - _downAt > _tap)
        {
            _firstTap = null;
        }
        else if (_firstTap is { } first && _downAt - first.When <= _tap && Distance(first.At, _down) <= Near)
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

    // The point the fingers hold, and how far apart they are: 0 for one.
    private (DiagramPoint At, double Apart) Hold() => _fingers is [var a, var b, ..]
        ? (new((a.At.X + b.At.X) / 2, (a.At.Y + b.At.Y) / 2), Distance(a.At, b.At))
        : (_fingers[0].At, 0);

    private void TapTwice()
    {
        if (_zoom.IsFitted)
        {
            _zoom.ZoomAt(_down.X, _down.Y, _reading / _zoom.Scale);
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
