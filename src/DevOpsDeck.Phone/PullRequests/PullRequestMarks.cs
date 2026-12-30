using DevOpsDeck.App.Features.PullRequests;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>
/// One pull request's viewed marks on the phone: the desktop's marks and writes, read once when the pull request is
/// known. Nothing of them is sent anywhere.
/// </summary>
/// <param name="writes">The one queue of the store's reads and writes.</param>
/// <param name="connection">What the project's marks are kept under.</param>
/// <param name="time">When a file is marked.</param>
public sealed class PullRequestMarks(ViewedMarkWrites writes, string connection, TimeProvider time)
{
    private readonly FileViewedMarks _marks = new();
    private string? _pullRequest;

    /// <summary>They were read, or a file was marked.</summary>
    public event Action? Changed;

    /// <summary>They can be shown and changed.</summary>
    public bool IsRead { get; private set; }

    /// <summary>Goes up with every change, for whoever draws them.</summary>
    public int Version { get; private set; }

    /// <summary>Viewed files are left out of the list, while the pull request is open.</summary>
    public bool HideViewed { get; private set; }

    public FileViewedState StateOf(ChangedFile file) => _marks.StateOf(file);

    public bool IsViewed(ChangedFile file) => _marks.IsViewed(file);

    public int CountViewed(IReadOnlyList<ChangedFile> files) => files.Count(_marks.IsViewed);

    public ChangedFile? NextNotViewed(IReadOnlyList<ChangedFile> files, string path) => _marks.NextNotViewed(files, path);

    public void Set(ChangedFile file, bool viewed)
    {
        if (!IsRead || _pullRequest is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        writes.Write(connection, _pullRequest, _marks.Set([file], viewed, now), now);
        Raise();
    }

    public void ToggleHideViewed()
    {
        HideViewed = !HideViewed;
        Raise();
    }

    /// <summary>Ends when they are read; done already before anybody asked.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>Ends when every mark given so far is stored.</summary>
    internal Task Written => writes.Done;

    /// <summary>Reads them, the first time it is asked.</summary>
    internal void Read(Guid repository, int pullRequest)
    {
        if (_pullRequest is null)
        {
            _pullRequest = ViewedMarkWrites.Key(repository, pullRequest);
            Reading = ReadAsync();
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            _marks.Replace(await writes.ReadAsync(connection, _pullRequest!));
        }
#pragma warning disable CA1031 // Marks that cannot be read are no marks: the files can still be read and marked.
        catch (Exception)
#pragma warning restore CA1031
        {
            _marks.Clear();
        }

        IsRead = true;
        Raise();
    }

    private void Raise()
    {
        Version++;
        Changed?.Invoke();
    }
}
