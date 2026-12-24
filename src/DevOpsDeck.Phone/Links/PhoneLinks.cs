namespace DevOpsDeck.Phone.Links;

/// <summary>What is done with a link from another app.</summary>
/// <param name="OpensApp">The app comes to the front: it has the link, or something to say about it.</param>
/// <param name="Browser">The address for the browser, or null.</param>
public sealed record LinkReceipt(bool OpensApp, Uri? Browser = null);

/// <summary>
/// Links from other apps: a tapped one, or one in a shared text. What the app shows is kept as its screen, in memory only,
/// until the app may show it: in front, after the lock, and after connecting. Until then nothing of it is read or seen.
/// </summary>
public sealed class PhoneLinks
{
    // A browser that was given an address sends it back at once, or it is another tap.
    private static readonly TimeSpan _backAtOnce = TimeSpan.FromSeconds(5);

    private readonly PhoneApp _app;
    private (Screen Screen, Guid Project, bool StartsApp)? _waiting;
    private string? _words;
    private bool _saidWaits;
    private (Uri Address, long At)? _toBrowser;
    private int _onTheWay;

    internal PhoneLinks(PhoneApp app) => _app = app;

    /// <summary>A link arrived. The last one counts.</summary>
    /// <param name="text">The address, or the text it is in.</param>
    /// <param name="isShared">It was shared, else tapped.</param>
    /// <param name="isFromBrowser">The browser sent it, that this app gives its own links to.</param>
    public LinkReceipt Receive(string? text, bool isShared, bool isFromBrowser = false)
    {
        var addresses = isShared ? LinkText.Shared(text) : LinkText.Tapped(text);
        var connection = _app.ConnectedTo;
        if (addresses.Select(a => LinkScreens.For(a, connection, _app.Profile?.Used?.Versioning)).FirstOrDefault(s => s is not null && _app.Session?.IsRefused(s) != true) is { } screen)
        {
            if (connection is null)
            {
                return Say(_app.CouldNotReadSettings ? LinkWords.NotKnown : LinkWords.NotConnected);
            }

            (_waiting, _words, _saidWaits) = ((screen, connection.ProjectId, !_app.WasOpened), null, false);
            _onTheWay++;
            _app.RaiseChanged();
            return new(OpensApp: true);
        }

        if (addresses.FirstOrDefault(LinkScreens.IsAzureDevOps) is not { } address)
        {
            // Android's filter lets a tapped one in by its host and path: a port, a name before the host or an odd host is seen
            // only here. It may be made to mislead, so the browser does not get it either.
            return Say(isShared ? LinkWords.NoLink : LinkWords.NotOpened);
        }

        // Sent back by the browser it was just given to: once more would go round for ever.
        var time = _app.Environment.Time;
        if (isFromBrowser && _toBrowser is { } last && last.Address == address && time.GetElapsedTime(last.At) < _backAtOnce)
        {
            return new(OpensApp: false);
        }

        _toBrowser = (address, time.GetTimestamp());
        return new(OpensApp: false, address);
    }

    /// <summary>The app comes to the front with <paramref name="words"/>.</summary>
    public LinkReceipt Say(string words)
    {
        _words = words;
        _onTheWay++;
        _app.RaiseChanged();
        return new(OpensApp: true);
    }

    /// <summary>
    /// The app was opened, by a link or by the person. Who opens it by hand is in the app: back from a link's screen then goes
    /// to My work and no longer to the mail.
    /// </summary>
    public void Opened()
    {
        if (_onTheWay > 0)
        {
            _onTheWay--;
        }
        else
        {
            _app.Navigation.Stay();
        }
    }

    /// <summary>What there is to say about a link, once, and only where the person sees it.</summary>
    public string? TakeWords()
    {
        if (_app.IsLocked || _app.IsAway)
        {
            return null;
        }

        if (_words is null && _waiting is not null && _app.Connecting is not null && !_saidWaits)
        {
            _saidWaits = true;
            return LinkWords.Waits;
        }

        var words = _words;
        _words = null;
        return words;
    }

    /// <summary>Shows the link that waits, when the app may show it now.</summary>
    internal void Open()
    {
        if (_waiting is not { } link || _app.Session is not { } session || _app.Front != PhoneFront.Screens || _app.IsAway)
        {
            return;
        }

        _waiting = null;
        if (session.Saved.ProjectId != link.Project)
        {
            _words = LinkWords.OtherProject;
            return;
        }

        _app.Navigation.Arrive(link.Screen is CodeLinkScreen code ? session.Find(code) ?? link.Screen : link.Screen, link.StartsApp);
    }

    /// <summary>The connection was removed, and what waited for it.</summary>
    internal void Forget() => (_waiting, _words, _toBrowser) = (null, null, null);
}
