using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// Whether Azure DevOps refused a save of this project's wiki with this token: nothing tells before the first one. A repository's
/// wiki is another matter than the project's own. F5 gives one more try, as a permission may have been given since.
/// </summary>
internal sealed class WikiEditAccess : IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly AppServices _services;
    private readonly Action _changed;
    private HashSet<string> _refused = [];
    private DateTimeOffset _since = DateTimeOffset.MinValue;
    private bool _isDisposed;

    public WikiEditAccess(ActiveConnection connection, AppServices services, Action changed)
    {
        (_connection, _services, _changed) = (connection, services, changed);
        services.Connection.TokenAccess.Changed += OnAccessChanged;
        Read = ReadAsync();
    }

    /// <summary>Completes once what was seen is read.</summary>
    public Task Read { get; private set; }

    /// <summary>The name of a save, which says what a refusal is about (<see cref="WriteScopes"/>).</summary>
    public static string SaveName(WikiPlace place) => place.Wiki.IsCode ? "save-code-wiki-page" : "save-wiki-page";

    /// <summary>Why <paramref name="place"/> cannot be written in, or null.</summary>
    public string? Problem(WikiPlace place) => WriteScopes.For(SaveName(place)) is { } write && _refused.Contains(write.What)
        ? $"Azure DevOps refused the last save here: {_connection.Http.SignIn.Lacks(TokenScopes.WikiEditing.Label, "you may not change this wiki")}. F5 lets you try again."
        : null;

    /// <summary>What was refused until now no longer counts.</summary>
    public void TryAgain()
    {
        _since = _services.Time.GetUtcNow();
        Read = ReadAsync();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _services.Connection.TokenAccess.Changed -= OnAccessChanged;
    }

    private void OnAccessChanged(object? sender, EventArgs e) => Read = ReadAsync();

    private async Task ReadAsync()
    {
        var writes = await _services.Connection.TokenAccess.ReadWritesAsync(_connection);
        HashSet<string> refused = [.. writes.Where(w => w.Refused && w.At > _since && w.Scope == TokenScopes.WikiEditing.Scope).Select(w => w.What)];
        if (!_isDisposed && !refused.SetEquals(_refused))
        {
            _refused = refused;
            _changed();
        }
    }
}
