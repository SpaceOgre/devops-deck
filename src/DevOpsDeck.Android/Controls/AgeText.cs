using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>How long ago something was ("3 h"), which moves on by itself each minute while the app is on screen.</summary>
internal sealed class AgeText : TextBlock
{
    private static readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromMinutes(1) };

    private readonly DateTimeOffset _at;
    private readonly TimeProvider _time;
    private readonly Func<string, string>? _words;

    static AgeText() => _minute.Tick += (_, _) => Moved?.Invoke();

    internal AgeText(DateTimeOffset at, TimeProvider time, Func<string, string>? words = null, string colour = "Text.Muted")
    {
        (_at, _time, _words) = (at, time, words);
        Ui.AsText(this, TextSize.Small, colour);
        Tell();
    }

    /// <summary>A minute went by while the app is on screen, or it came back.</summary>
    internal static event Action? Moved;

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>The app is on screen, or not any more: then no time passes here.</summary>
    internal static void Run(bool isOnScreen)
    {
        _minute.IsEnabled = isOnScreen;
        if (isOnScreen)
        {
            Moved?.Invoke();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Moved += Tell;
        Tell();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Moved -= Tell;
        base.OnDetachedFromVisualTree(e);
    }

    private void Tell()
    {
        var age = TimeText.Age(_at, _time.GetUtcNow());
        Text = _words is null ? age : _words(age);
    }
}
