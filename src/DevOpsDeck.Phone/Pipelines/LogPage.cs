using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>A log as read: its rows, and the line it begins at.</summary>
/// <param name="Rows">Its last lines, under a sentence about what was left out.</param>
/// <param name="FirstError">The number of its first error, or null.</param>
/// <param name="LastLine">The number of its last line, or null: it is empty.</param>
public sealed record StepLog(IReadOnlyList<FileRow> Rows, long? FirstError, long? LastLine);

/// <summary>
/// The log of one step. One request, or three for a log over <see cref="Limits"/>: how many lines it has, then only its last
/// ones (at most three more, when those are much longer than its first). In memory only while it is open, and never in the app's own log.
/// </summary>
public sealed class LogPage
{
    /// <summary>A phone keeps and downloads much less of a log than the desktop: 2 MB at most in each read of its text.</summary>
    public static readonly TextTailLimits Limits = new(MaxLines: 5_000, MaxKeptBytes: 2L * 1024 * 1024, MaxLineChars: 2_000, MaxDownloadBytes: 2L * 1024 * 1024);

    private readonly LogScreen _screen;
    private readonly RunPage _run;
    private readonly ActiveConnection _connection;
    private Task? _reading;
    private bool _isClosed;
    private bool _began;

    internal LogPage(LogScreen screen, RunPage run, ActiveConnection connection, TimeProvider time)
    {
        _screen = screen;
        _run = run;
        _connection = connection;
        Log = new(ReadSubject.Log, time);
        Log.Changed += OnChanged;
        Find.Changed += OnChanged;
        run.Changed += OnChanged;
    }

    public event Action? Changed;

    public Load<StepLog> Log { get; }

    public FindInFile Find { get; } = new();

    public IReadOnlyList<FileRow> Rows => Log.Value?.Rows ?? [];

    /// <summary>Its job and step; null while the run is not read (after a restart).</summary>
    public LogPlace? Place => _run.PlaceOf(_screen.LogId);

    public PipelineRunSnapshot? Run => _run.Shown;

    /// <summary>The log's page in the browser, else the run's.</summary>
    public Uri Address => Place is { } place ? PipelineRunRules.StepLogUrl(_connection, _screen.RunId, place.Job.Id, place.Step?.Id) : _run.Address;

    public Task OpenAsync() => ReadAsync(pulled: false);

    public Task RefreshAsync() => ReadAsync(pulled: true);

    internal void Close()
    {
        _isClosed = true;
        _run.Changed -= OnChanged;
        Log.Stop();
    }

    /// <summary>The rows of a log's end.</summary>
    internal static StepLog Of(LogRead read)
    {
        var rows = new List<FileRow>();
        if (LoadJobLog.NoteFor(read.Tail, Limits) is { } note)
        {
            rows.Add(new NoteRow(note));
        }

        var document = read.Document;
        rows.AddRange(document.Lines
            .Where(l => l.Kind != LogLineKind.EndGroup)
            .Select(l => new CodeRow(l.Number.ToString(CultureInfo.InvariantCulture), LineChange.None, l.Text, [], []) { Log = l.Kind }));
        if (document.Lines.Count == 0)
        {
            rows.Add(new NoteRow("This log is empty."));
        }

        return new(rows, document.FirstError >= 0 ? document.Lines[document.FirstError].Number : null, (rows[^1] as CodeRow)?.Number is { } last ? long.Parse(last, CultureInfo.InvariantCulture) : null);
    }

    private void OnChanged()
    {
        // Before anyone draws: marks and count belong to these rows.
        Find.Look(Rows);
        Changed?.Invoke();
    }

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        return _reading is { IsCompleted: false } running ? running : _reading = RunAsync();

        async Task RunAsync()
        {
            // Which step it is, and whether it failed: known when it was opened from its run.
            var run = Place is null ? _run.OpenAsync() : Task.CompletedTask;

            // The log of a finished step does not change.
            if (pulled || Log.IsDue && (Log.Value is null || Log.Trouble is not null || Place is not { IsFinished: true }))
            {
                await Log.RunAsync(async ct =>
                {
                    var read = await LoadJobLog.ReadAsync(
                        _connection.Builds, _connection.Project, _screen.RunId, _screen.LogId, string.Empty, ct, Limits);
                    return await Task.Run(() => Of(read), ct);
                });
            }

            await run;
            Begin();
        }
    }

    // Once: a failed step at its first error, or at its end; a running one at its end. After that the finger decides.
    private void Begin()
    {
        if (_isClosed || _began || Log.Value is not { } log)
        {
            return;
        }

        _began = true;
        if (Place is { } place && (place.HasFailed ? log.FirstError ?? log.LastLine : place.IsFinished ? null : log.LastLine) is { } line)
        {
            Find.GoTo((int)line);
        }
    }
}
