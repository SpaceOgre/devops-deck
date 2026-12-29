using System.Globalization;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>
/// One changed file of a pull request, with its threads in place. At most two requests: the file before and after, and none
/// when the pull request still has this version of it in memory. Nothing of it is ever stored.
/// </summary>
public sealed class FilePage
{
    private readonly ActiveConnection _connection;
    private readonly HashSet<int> _opened = [];
    private readonly TimeProvider _time;
    private Task? _reading;
    private bool _isClosed;
    private bool _soughtAll;
    private (LoadedFileDiff From, IReadOnlyList<PullRequestThread> Threads, int Opened, bool OpenAll, IReadOnlyList<FileRow> Rows)? _built;

    private bool OpensAll => IsWhole || _soughtAll;

    // The version shown, and the comments that were read with it: newer comments have other line numbers than an older file.
    private FileVersions? _versions;
    private IReadOnlyList<PullRequestThread> _threads = [];

    internal FilePage(PullRequestPage pullRequest, string path, ActiveConnection connection, TimeProvider time)
    {
        PullRequest = pullRequest;
        Path = path;
        _connection = connection;
        _time = time;
        Diff = new(ReadSubject.File, time);
        Diff.Changed += OnChanged;
        Find.Changed += OnChanged;
        pullRequest.Changed += OnChanged;
    }

    public event Action? Changed;

    public PullRequestPage PullRequest { get; }

    public string Path { get; }

    public ChangedFile? File => PullRequest.File(Path);

    public Load<LoadedFileDiff> Diff { get; }

    /// <summary>Every unchanged line shows, as chosen for all files.</summary>
    public bool IsWhole { get; private set; }

    /// <summary>Find in this file. Once it is opened every unchanged line shows, so that it misses none.</summary>
    public FindInFile Find { get; } = new();

    /// <summary>What to say about the file: it, or the pull request around it, could not be read.</summary>
    public Trouble? Trouble => Diff.Trouble ?? PullRequest.Details.Trouble ?? PullRequest.Files.Trouble
        ?? (Diff is { Value: null, IsReading: false } ? PullRequest.Stops : null)
        ?? (PullRequest.Files is { IsReading: false, Value: { } files } && File is null
            ? new Trouble(TroubleKind.CannotBeRead, files.MayHaveMore
                ? $"The pull request has more changed files than the {files.Read.ToString(CultureInfo.InvariantCulture)} the app reads, and this one is not among those. The browser shows them all."
                : "This file is not among the pull request's changed files.")
            : null);

    /// <summary>Its place among the changed files, from 0, or -1.</summary>
    public int Index => PullRequest.Files.Value is { } files && File is { } file ? files.Shown.ToList().IndexOf(file) : -1;

    public int Count => PullRequest.Files.Value?.Shown.Count ?? 0;

    /// <summary>The path <paramref name="step"/> files further, or null at the ends.</summary>
    public string? Neighbour(int step)
    {
        var index = Index;
        return index >= 0 && index + step >= 0 && index + step < Count ? PullRequest.Files.Value!.Shown[index + step].Path : null;
    }

    /// <summary>The same list until something in it is another.</summary>
    public IReadOnlyList<FileRow> Rows
    {
        get
        {
            if (Diff.Value is not { } loaded)
            {
                return [];
            }

            if (_built is not { } built || !ReferenceEquals(built.From, loaded) || !ReferenceEquals(built.Threads, _threads)
                || built.Opened != _opened.Count || built.OpenAll != OpensAll)
            {
                _built = built = (loaded, _threads, _opened.Count, OpensAll, FileRows.Build(loaded, _threads, _versions?.IterationId ?? 0, _opened, OpensAll));
            }

            return built.Rows;
        }
    }

    /// <summary>Shows the unchanged lines of a gap.</summary>
    public void OpenGap(int key)
    {
        if (_opened.Add(key))
        {
            OnChanged();
        }
    }

    /// <summary>
    /// Shows every unchanged line, or only those beside a change and in the gaps that were opened by hand. It reads nothing.
    /// </summary>
    public void ShowWhole(bool whole)
    {
        if (whole != IsWhole)
        {
            IsWhole = whole;

            // What finding opened closes with it, so that turning it off shows.
            _soughtAll &= whole || Find.IsOpen;
            OnChanged();
        }
    }

    /// <summary>Reads what is due of the pull request, and the file when this version of it was not read yet.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads the pull request again (pulled down), and the file when it changed or could not be read.</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>The page is closed: what it holds can go.</summary>
    public void Close()
    {
        _isClosed = true;
        PullRequest.Changed -= OnChanged;
        Diff.Stop();
    }

    private void OnChanged()
    {
        _soughtAll |= Find.IsOpen;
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
            // At once what is in memory, also when nothing can be read now.
            ShowKept();
            await (pulled ? PullRequest.RefreshAsync() : PullRequest.OpenAsync());
            if (_isClosed || ShowKept()
                || PullRequest is not { Details: { Trouble: null, Value: { } details }, Files: { Trouble: null, Value: { } files } } || File is not { } file
                || !pulled && (PullRequest.Stops is not null || Diff.Trouble is not null && !Diff.IsDue))
            {
                return;
            }

            if (await Diff.RunAsync(ct => LoadFileDiff.LoadAsync(_connection, details.Snapshot, file, files.Versions, ct)) && !_isClosed)
            {
                PullRequest.Keep(file, files.Versions, Diff.Value!, _time.GetUtcNow());
                ShowKept();
            }
        }
    }

    // The version of the file that the pull request has now, with the comments of now; false when it was not read yet. The
    // files must be as new as the comments: when only they could not be read again, new comments would stand on old lines.
    private bool ShowKept()
    {
        if (PullRequest is not { Details: { Value: { } details, ReadAt: { } detailsAt }, Files: { Value: { } files, ReadAt: { } filesAt, Trouble: null } }
            || filesAt < detailsAt || File is not { } file || PullRequest.Kept(file, files.Versions) is not { } kept)
        {
            return false;
        }

        // The same list while every card is the same: the rows are built from it.
        _versions = files.Versions;
        PullRequestThread[] cards = [.. details.Threads.Select(PullRequest.CardOf)];
        if (!cards.SequenceEqual(_threads, ReferenceEqualityComparer.Instance))
        {
            _threads = cards;
        }

        Diff.Take(kept.Diff, kept.ReadAt);
        OnChanged();
        return true;
    }
}
