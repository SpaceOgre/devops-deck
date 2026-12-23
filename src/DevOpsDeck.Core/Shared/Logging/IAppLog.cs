namespace DevOpsDeck.App.Shared.Logging;

/// <summary>How much a log line matters.</summary>
public enum LogLevel
{
    /// <summary>Something that happened as expected (start-up, an action sent).</summary>
    Info,

    /// <summary>Something failed and the app carried on (a request, a refresh, a picture).</summary>
    Warning,

    /// <summary>Something failed that should not have (an unhandled exception).</summary>
    Error,
}

/// <summary>
/// The app's log (<see cref="FileAppLog"/>: <c>logs/devopsdeck.log</c> in the data folder). One line per call: UTC time,
/// level, area and message. Never throws. What goes in it is decided by the callers, under one rule: never a token, an
/// <c>Authorization</c> header, a request or response body, a query string or comment text (see docs/agents/platform.md, "Logging").
/// </summary>
public interface IAppLog
{
    /// <summary>Writes one line. <paramref name="area"/> is a short word (<c>app</c>, <c>ado</c>, <c>sync</c>).</summary>
    void Write(LogLevel level, string area, string message);
}

/// <summary>Short forms of <see cref="IAppLog.Write"/>.</summary>
public static class AppLogExtensions
{
    public static void Info(this IAppLog log, string area, string message) => log?.Write(LogLevel.Info, area, message);

    public static void Warning(this IAppLog log, string area, string message) => log?.Write(LogLevel.Warning, area, message);

    public static void Error(this IAppLog log, string area, string message) => log?.Write(LogLevel.Error, area, message);
}

/// <summary>A log that keeps nothing (tests, and parts built without one).</summary>
public sealed class NullAppLog : IAppLog
{
    public static readonly NullAppLog Instance = new();

    private NullAppLog()
    {
    }

    public void Write(LogLevel level, string area, string message)
    {
    }
}
