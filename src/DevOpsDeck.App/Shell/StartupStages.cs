using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// <c>--startup-stages &lt;file&gt;</c>, read with <c>--startup-probe</c>: the milliseconds from process start at which each
/// start-up stage was reached, appended to <c>&lt;file&gt;</c> as <c>stage&lt;tab&gt;ms</c> lines (one run per block, ended
/// by a line <c>--</c>) when the probe exits. Without the argument every call is a field read and nothing more. The stages,
/// in order, are <see cref="Names"/>; the guide's "Start-up path" says what each covers.
/// </summary>
internal static class StartupStages
{
    public const string Argument = "--startup-stages";

    /// <summary><c>Main</c> entered: the runtime is up.</summary>
    public const string Main = "main";

    /// <summary>Avalonia's platform is set up (windowing, Skia, ANGLE) and <c>App.Initialize</c> starts.</summary>
    public const string Platform = "platform";

    /// <summary><c>App.axaml</c> is loaded: tokens, icons, control themes, Fluent.</summary>
    public const string Resources = "resources";

    /// <summary>The services are built: log, settings, secrets, snapshot store (not yet opened), sync, connection service.</summary>
    public const string Services = "services";

    /// <summary>The window's view model (rail, notification service, side pane) and the window itself are created.</summary>
    public const string Window = "window";

    /// <summary>The saved connection is loaded, its check started, the first page's view model created, notifications and tray started.</summary>
    public const string FirstPage = "first-page";

    /// <summary>The start-up code is done; Avalonia shows the window (it builds and lays out the first page's view).</summary>
    public const string Shown = "shown";

    /// <summary>The window is laid out and opened (<c>Window.Opened</c>).</summary>
    public const string Opened = "opened";

    /// <summary>The first frame is drawn: what <c>--startup-probe</c> writes.</summary>
    public const string FirstFrame = "first-frame";

    /// <summary>
    /// The UI thread first reached background priority after <see cref="Opened"/>: what <c>--startup-probe</c> wrote up to
    /// 2026-12-17. It races with the first page's data (with fixtures, often after it), so it is kept for comparison only.
    /// </summary>
    public const string Idle = "idle";

    /// <summary>The stages in the order they are reached.</summary>
    public static IReadOnlyList<string> Names { get; } = [Main, Platform, Resources, Services, Window, FirstPage, Shown, Opened, FirstFrame, Idle];

    private static readonly List<(string Stage, double Milliseconds)> _marks = [];
    private static string? _output;
    private static DateTime _processStart;

    /// <summary>Starts recording when <paramref name="args"/> has <see cref="Argument"/>; marks <see cref="Main"/>.</summary>
    public static void Begin(IReadOnlyList<string> args)
    {
        _output = StartupProbe.ReadValue(args, Argument);
        if (_output is not null)
        {
            _processStart = Process.GetCurrentProcess().StartTime;
        }

        Mark(Main);
    }

    /// <summary>Records that <paramref name="stage"/> is reached now (nothing without <see cref="Argument"/>).</summary>
    public static void Mark(string stage)
    {
        if (_output is not null)
        {
            Mark(stage, (DateTime.Now - _processStart).TotalMilliseconds);
        }
    }

    /// <summary>Records that <paramref name="stage"/> was reached <paramref name="milliseconds"/> after process start.</summary>
    public static void Mark(string stage, double milliseconds)
    {
        if (_output is null)
        {
            return;
        }

        lock (_marks)
        {
            _marks.Add((stage, milliseconds));
        }
    }

    /// <summary>The milliseconds since the process started (the OS's start time, so the runtime's own start is included).</summary>
    public static double SinceProcessStart() => (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    /// <summary>Appends the stages reached to the file, if <see cref="Argument"/> was given.</summary>
    public static void Write()
    {
        if (_output is null)
        {
            return;
        }

        string text;
        lock (_marks)
        {
            text = Format(_marks);
        }

        File.AppendAllText(_output, text);
    }

    /// <summary>One block: a <c>stage&lt;tab&gt;ms</c> line per mark, earliest first, then <c>--</c>.</summary>
    internal static string Format(IEnumerable<(string Stage, double Milliseconds)> marks)
    {
        var text = new StringBuilder();
        foreach (var (stage, milliseconds) in marks.OrderBy(m => m.Milliseconds))
        {
            text.Append(stage).Append('\t').Append(milliseconds.ToString("F0", CultureInfo.InvariantCulture)).Append('\n');
        }

        return text.Append("--\n").ToString();
    }
}
