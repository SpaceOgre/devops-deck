namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Where a picture is in the room it is looked at in, and how large: the whole of it fits at first, and stays fitted while
/// the room changes until it is zoomed or moved. It cannot be moved out of sight.
/// </summary>
internal sealed class DiagramZoom
{
    /// <summary>One press of + or −, or one step of the wheel.</summary>
    public const double Step = 1.25;

    private const double Largest = 4;
    private const double LargestFitted = 2;

    private (double Width, double Height) _picture = (1, 1);
    private (double Width, double Height) _room = (1, 1);

    /// <summary>How many times the picture's own size.</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>The picture's left edge in the room.</summary>
    public double X { get; private set; }

    /// <summary>The picture's top edge in the room.</summary>
    public double Y { get; private set; }

    /// <summary>Whether the whole picture is shown, as large as it fits.</summary>
    public bool IsFitted { get; private set; } = true;

    private double Fitted => Math.Min(LargestFitted, Math.Min(_room.Width / _picture.Width, _room.Height / _picture.Height));

    /// <summary>Takes a picture and a room of these sizes.</summary>
    public void Take(double pictureWidth, double pictureHeight, double roomWidth, double roomHeight)
    {
        var before = _room;
        _picture = (Math.Max(1, pictureWidth), Math.Max(1, pictureHeight));
        _room = (Math.Max(1, roomWidth), Math.Max(1, roomHeight));
        if (IsFitted)
        {
            Fit();
        }
        else
        {
            // What was in the middle stays there.
            Place(X + ((_room.Width - before.Width) / 2), Y + ((_room.Height - before.Height) / 2));
        }
    }

    /// <summary>Shows the whole picture.</summary>
    public void Fit()
    {
        IsFitted = true;
        Scale = Fitted;
        Place(0, 0);
    }

    /// <summary>Shows a point of the picture in the middle of the room, or as near to it as the picture's edges let it, at a scale.</summary>
    public void Show(double x, double y, double scale)
    {
        IsFitted = false;
        Scale = Math.Clamp(scale, Math.Min(1, Fitted), Largest);
        Place((_room.Width / 2) - (x * Scale), (_room.Height / 2) - (y * Scale));
    }

    /// <summary>Makes the picture <paramref name="factor"/> times as large; what is at the point stays there.</summary>
    public void ZoomAt(double x, double y, double factor)
    {
        var scale = Math.Clamp(Scale * factor, Math.Min(1, Fitted), Largest);
        var (left, top) = (x - ((x - X) * scale / Scale), y - ((y - Y) * scale / Scale));
        IsFitted = false;
        Scale = scale;
        Place(left, top);
    }

    /// <summary>The same around the middle of the room.</summary>
    public void Zoom(double factor) => ZoomAt(_room.Width / 2, _room.Height / 2, factor);

    /// <summary>Moves the picture.</summary>
    public void Move(double x, double y)
    {
        // A picture that is all in sight has nowhere to go, and stays fitted.
        var before = (X, Y);
        Place(X + x, Y + y);
        IsFitted &= before == (X, Y);
    }

    // In a side that has the room for all of it the picture is in the middle, else it fills the room.
    private void Place(double x, double y) =>
        (X, Y) = (Along(x, _picture.Width * Scale, _room.Width), Along(y, _picture.Height * Scale, _room.Height));

    private static double Along(double at, double length, double room) =>
        length <= room ? (room - length) / 2 : Math.Clamp(at, room - length, 0);
}
