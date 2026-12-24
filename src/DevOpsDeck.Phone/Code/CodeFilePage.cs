using System.Globalization;
using System.Security.Cryptography;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Code;

/// <summary>A file as read: its lines, or in a sentence why there are none.</summary>
public sealed class CodeFile
{
    private readonly byte[] _hash;

    private CodeFile(IReadOnlyList<FileRow> rows, DiffText? text, byte[] hash) => (Rows, Text, _hash) = (rows, text, hash);

    public IReadOnlyList<FileRow> Rows { get; }

    /// <summary>Its text, when its lines are shown.</summary>
    internal DiffText? Text { get; }

    /// <summary>The file of <paramref name="bytes"/>, or <paramref name="before"/> when it is the same: then nothing is drawn again.</summary>
    /// <param name="path">Its path, for its language.</param>
    /// <param name="bytes">What was read; null: it is larger than what is read.</param>
    /// <param name="before">What was read before, or null.</param>
    /// <param name="cancellationToken">Stops the colouring.</param>
    internal static CodeFile Of(string path, byte[]? bytes, CodeFile? before, CancellationToken cancellationToken)
    {
        if (bytes is null)
        {
            return Without($"This file is larger than {LoadFileDiff.Size(LoadFileDiff.MaxBytes)}, so it is not shown here. The browser shows it.");
        }

        var hash = SHA256.HashData(bytes);
        if (before is not null && before._hash.AsSpan().SequenceEqual(hash))
        {
            return before;
        }

        var text = DiffText.Read(bytes);
        if (text.IsBinary)
        {
            return Without($"This is a binary file ({LoadFileDiff.Size(bytes.Length)}), so there is no text to show. The browser shows it.");
        }

        if (text.Lines.Count == 0)
        {
            return Without("This file is empty.");
        }

        if (text.Lines.Count > LoadFileDiff.MaxLines)
        {
            return Without(string.Create(CultureInfo.InvariantCulture,
                $"This file has {text.Lines.Count:N0} lines, more than the {LoadFileDiff.MaxLines:N0} the app shows. The browser shows it."));
        }

        var rows = new List<FileRow>();
        if (text.Encoding == TextEncodingKind.Latin1)
        {
            rows.Add(new NoteRow("Not valid UTF-8 and no byte order mark: read as Latin-1, so some characters may show wrong."));
        }

        SyntaxToken[][]? tokens = null;
        if (CodeLanguages.IdOfPath(path) is { } language)
        {
            if (LoadFileDiff.Colourable(text))
            {
                tokens = CodeTokenizer.Shared.TokenizeFile(language, text.Lines, cancellationToken);
            }
            else
            {
                rows.Add(new NoteRow("No syntax colours: the file is too long for them."));
            }
        }

        for (var i = 0; i < text.Lines.Count; i++)
        {
            rows.AddRange(FileRows.Line(i, LineChange.None, text.Lines[i], tokens?[i] ?? [], []));
        }

        return new(rows, text, hash);

        static CodeFile Without(string reason) => new([new NoteRow(reason)], null, []);
    }
}

/// <summary>
/// One file of a repository on one branch: one request, bounded, and nothing of it is ever stored. Opened from a search it
/// begins at the hit, with the word that was searched for marked.
/// </summary>
public sealed class CodeFilePage
{
    private readonly ActiveConnection _connection;
    private readonly RepositoriesPage _repositories;
    private readonly CodeFileScreen _screen;
    private readonly IReadOnlyList<string> _words;
    private Task? _reading;
    private bool _isClosed;
    private bool _wentToHit;

    /// <param name="screen">What to show.</param>
    /// <param name="searched">What was searched for when a search found it, or null.</param>
    /// <param name="connection">The connection.</param>
    /// <param name="repositories">The Code place.</param>
    internal CodeFilePage(CodeFileScreen screen, string? searched, ActiveConnection connection, RepositoriesPage repositories)
    {
        _screen = screen;
        _words = CodeWords.In(searched ?? string.Empty);
        _connection = connection;
        _repositories = repositories;
        File = repositories.Stops.New<CodeFile>(ReadSubject.FileOnBranch);
        File.Changed += OnChanged;
        Find.Changed += OnChanged;
        repositories.Changed += OnChanged;
    }

    public event Action? Changed;

    public string Path => _screen.Path;

    public string Branch => _screen.Branch;

    public string? RepositoryName => _repositories.NameOf(_screen.Repository);

    public Load<CodeFile> File { get; }

    public FindInFile Find { get; } = new();

    public IReadOnlyList<FileRow> Rows => File.Value?.Rows ?? [];

    public Trouble? Trouble => File.Trouble ?? (File is { Value: null, IsReading: false } ? _repositories.Stops.Current : null);

    /// <summary>The file's page on this branch in the browser; null while the repository's name is not known.</summary>
    public Uri? Address => CodePaths.Address(_connection, RepositoryName, Path, Branch);

    public Task OpenAsync() => ReadAsync(pulled: false);

    public Task RefreshAsync() => ReadAsync(pulled: true);

    public void Close()
    {
        _isClosed = true;
        _repositories.Changed -= OnChanged;
        File.Stop();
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
            var name = RepositoryName is null ? _repositories.OpenAsync() : Task.CompletedTask;
            if (pulled || File.IsDue && _repositories.Stops.Current is null)
            {
                var before = File.Value;
                var isRead = await File.RunAsync(async ct =>
                {
                    var bytes = await _connection.Git.GetBranchItemContentAsync(_connection.Project, _screen.Repository, Path, Branch, LoadFileDiff.MaxBytes, ct);
                    return await Task.Run(() => CodeFile.Of(Path, bytes, before, ct), ct);
                });
                if (isRead && !_isClosed)
                {
                    Show(File.Value!);
                }
            }

            await name;
            if (!_isClosed && File is { Trouble: null, Value: not null })
            {
                _repositories.Opened(_screen.Repository, Branch);
            }
        }
    }

    private void Show(CodeFile file)
    {
        if (_wentToHit || file.Text is not { } text)
        {
            return;
        }

        // Once: after that the finger decides.
        _wentToHit = true;
        if (CodeWords.Find(text, _words, _screen.Offset, _screen.Line) is { } hit)
        {
            Find.Begin(hit.Word, hit.Line);
        }
        else if (_screen.Line is { } line)
        {
            Find.GoTo(line);
        }
    }
}
