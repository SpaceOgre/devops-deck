using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An <see cref="IAppLog"/> that keeps its lines in memory, as the file log would write them (area: message).</summary>
internal sealed class MemoryLog : IAppLog
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    public void Write(LogLevel level, string area, string message)
    {
        lock (_gate)
        {
            _lines.Add($"{level} {area}: {message}");
        }
    }

    public override string ToString() => string.Join(Environment.NewLine, Lines);
}
