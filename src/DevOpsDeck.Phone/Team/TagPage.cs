using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Team;

/// <summary>What the screen of a new tag shows once it was read: the question, or why there is none.</summary>
/// <param name="Question">What is asked; null when nothing can be created.</param>
/// <param name="Why">Why not, as a sentence; null with a question.</param>
/// <param name="IsOver">Reading it again cannot help: what can be tagged is on Releases.</param>
public sealed record TagAsked(TagQuestion? Question, string? Why, bool IsOver = false);

/// <summary>
/// The screen that tags the next version: nothing is chosen on it, so it is the question at once. It reads all of it when it is opened, and
/// again when it is pulled down or when something was not as it was shown: then it is another question, and names are typed anew.
/// </summary>
public sealed class TagPage
{
    private readonly ActiveConnection _connection;
    private readonly ReleasesPage _releases;
    private readonly VersionTags _tags;
    private TagWanted? _wanted;
    private bool _isClosed;

    internal TagPage(TagScreen screen, ActiveConnection connection, ReleasesPage releases, VersionTags tags, TimeProvider time)
    {
        (Screen, _connection, _releases, _tags) = (screen, connection, releases, tags);
        Read = new(ReadSubject.Versions, time);
        Read.Changed += OnChanged;
        tags.Changed += OnChanged;
    }

    public event Action? Changed;

    public TagScreen Screen { get; }

    public Load<TagAsked> Read { get; }

    /// <summary>The heading before it is known which version it is.</summary>
    public const string NoTitle = "Tag a version";

    /// <summary>The heading: the question, or what it would be about.</summary>
    public string Title => Question?.Title ?? (_wanted is { } wanted ? $"Tag {wanted.Name}" : NoTitle);

    /// <summary>What is asked now, or null.</summary>
    public TagQuestion? Question => Read.Value?.Question;

    /// <summary>Why the last try created nothing, or why there is nothing to ask; null for neither.</summary>
    public string? Problem => Question?.Problem ?? Kept ?? Read.Value?.Why;

    /// <summary>What a refused tag most likely needs, as long as none was taken since; else null.</summary>
    public string? Missing => _tags.WasRefused() ? $"The last tag with this token was refused. It may lack {WriteScopes.Code}." : null;

    /// <summary>Why the button is off; null when it is not.</summary>
    public string? WhyNot => Question is not { } question ? null
        : _tags.IsSending(question) ? null
        : _tags.WhyNot ?? (Read.IsReading ? "What is there now is being read." : Read.Trouble is not null ? "It could not be read again."
            : IsFromBefore ? "The tags have to be read again first. Tap Read again." : null);

    /// <summary>There is nothing to ask, and reading it again would not change that: the way on is Releases, which is read again.</summary>
    public bool IsOver => Read is { IsReading: false, Trouble: null, Value: { Question: null, IsOver: true } };

    /// <summary>It can, and has to, be read again here before anything goes.</summary>
    public bool CanReadAgain => !IsOver && !Read.IsReading && !_tags.IsBusy && (Question is null || Read.Trouble is not null || IsFromBefore);

    // It was read before a tag whose answer did not come, so it does not say whether that one is there.
    private bool IsFromBefore => Question is { } question && question.Moment < _tags.Moment;

    /// <summary>The question can be confirmed.</summary>
    public bool CanConfirm => !_isClosed && Question is { IsReady: true } && WhyNot is null && !_tags.IsBusy;

    // Why the one before did not go, over the question that was read since.
    private string? Kept { get; set; }

    /// <summary>Reads what there is to create, once.</summary>
    public Task OpenAsync() => Read is { Value: null, IsReading: false, Trouble: null } ? ReadAsync() : Task.CompletedTask;

    /// <summary>Reads it again (pulled down, or tried again).</summary>
    public Task RefreshAsync()
    {
        if (_tags.IsBusy || Read.IsReading)
        {
            return Task.CompletedTask;
        }

        Kept = null;
        return ReadAsync();
    }

    /// <summary>The person tapped the button.</summary>
    /// <param name="ask">Android's own question.</param>
    public Task ConfirmAsync(Func<TagQuestion, Task<bool>> ask) => CanConfirm ? _tags.ConfirmAsync(Question!, ask) : Task.CompletedTask;

    /// <summary>Something was not as it was shown: why stays, and what is there now is asked about.</summary>
    internal Task ReadAgainAsync(string why)
    {
        Kept = why;
        return ReadAsync();
    }

    internal void Close()
    {
        _isClosed = true;
        Read.Changed -= OnChanged;
        _tags.Changed -= OnChanged;
        Read.Stop();
    }

    private async Task ReadAsync()
    {
        if (_isClosed)
        {
            return;
        }

        // As the Releases tab had it when it was opened. What changed since is found by the read.
        _wanted ??= _releases.ToTag(Screen.Version);
        if (_wanted is not { } wanted)
        {
            Read.Take(new TagAsked(null, "This version is not among those that can be tagged now. Look at Releases again.", IsOver: true), _releases.Time.GetUtcNow());
            return;
        }

        var moment = _tags.Moment;
        await Read.RunAsync(async ct =>
        {
            var look = await _tags.ReadAsync(wanted, _connection, ct);
            ct.ThrowIfCancellationRequested();
            _tags.Seen(moment, look.Tags.Select(t => (t.Name, t.CommitId)));
            if (look is TagLook.Not)
            {
                // Releases offered it, so what stands there may not be of now.
                _releases.Versions.Outdate(null);
            }

            return look switch
            {
                TagLook.Found found => new TagAsked(_tags.Ask(found.Plan, moment), null),
                TagLook.Not not => new TagAsked(null, not.Why, not.IsOver),
            };
        });
    }

    private void OnChanged() => Changed?.Invoke();
}
