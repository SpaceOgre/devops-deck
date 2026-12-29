namespace DevOpsDeck.Phone.Links;

/// <summary>What the app says about links from other apps.</summary>
public static class LinkWords
{
    public const string NotConnected = "Connect to Azure DevOps first, then open the link again.";

    public const string NotKnown = "The app could not read its settings when the link came. Open the link again.";

    public const string Waits = "The link opens when you are done here.";

    /// <param name="write">What is on its way, as a sentence.</param>
    internal static string WaitsFor(string write) => $"{write} The link opens when that is done.";

    public const string OtherProject = "The link was for the project you had before, so it did not open. Open it again.";

    public const string NoLink = "There is no Azure DevOps link in what you shared.";

    public const string NotOpened = "This link is not written as an Azure DevOps link is, so it was not opened.";

    public const string NoBrowser = "This phone has no browser for that link.";

    public const string Title = "Open Azure DevOps links here";

    public const string How = "When a link opens in the browser";

    /// <summary>What the person does on Android's page. Its words are Android's own, and may differ on another phone.</summary>
    public const string Steps = "On Android's page: choose \"In the app\" (or turn on \"Open supported links\"), tap \"Add link\", tick both addresses, add them and come back. "
        + "It looks a little different on each phone.";

    /// <summary>Behind <see cref="How"/>, a paragraph each.</summary>
    public static IReadOnlyList<string> Explained { get; } =
    [
        "Some mail apps, Outlook for one, can change the links in an email. Then the link opens in the browser.",
        "From there, or by holding the link: Share, then DevOpsDeck. This works without the setting too.",
        "Work items, pull requests, pipeline runs, wiki pages, files and folders of the projects on this phone open here. Everything else opens in the browser.",
    ];
}

/// <summary>What Android says about giving the app its links.</summary>
/// <param name="IsAllowed">"Open supported links" is on.</param>
/// <param name="Hosts">The addresses the app asks for, and whether each is ticked.</param>
public sealed record LinkSetup(bool IsAllowed, IReadOnlyDictionary<string, bool> Hosts)
{
    public bool IsOn => IsAllowed && Hosts.Count > 0 && Hosts.Values.All(h => h);

    /// <summary>What is under <see cref="LinkWords.Title"/>; null for <paramref name="setup"/> is a phone that does not say.</summary>
    public static string Under(LinkSetup? setup)
    {
        const string From = "From emails, chat and the browser.";
        if (setup is null)
        {
            return $"{From} Android does not say whether it is on.";
        }

        if (setup.IsOn)
        {
            return $"On. {From}";
        }

        var ticked = setup.Hosts.Where(h => h.Value).Select(h => h.Key).Order(StringComparer.Ordinal).ToList();
        return !setup.IsAllowed || ticked.Count == 0
            ? $"{From} Android asks you to turn it on once."
            : $"On for {string.Join(" and ", ticked)} only. Tick the other address too.";
    }

    public static string Button(LinkSetup? setup) => setup switch
    {
        null => "Open",
        { IsOn: true } => "Change",
        _ => "Turn on",
    };
}
