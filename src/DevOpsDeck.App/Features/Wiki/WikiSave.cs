using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>The text is the page's now.</summary>
/// <param name="Content">That text, as it was sent: what was typed since is not in it.</param>
/// <param name="MayHaveReplaced">A new page was answered as one that was there: something made in that very moment may be in its history.</param>
public sealed record WikiSaved(string Content, bool MayHaveReplaced = false);

/// <summary>The page has a text this one was not written from: another person's, which is not overwritten.</summary>
/// <param name="Content">That text.</param>
/// <param name="Version">Its version.</param>
/// <param name="MayHoldMine">
/// This text was sent and no answer came: it may have been there, and somebody may have taken it out again. That is so for any other text,
/// also the very one this was written from.
/// </param>
public sealed record WikiChangedMeanwhile(string Content, string Version, bool MayHoldMine = false);

/// <summary>The page is not in the wiki any more.</summary>
/// <param name="MayHoldMine">This text was sent before and no answer came: what is known of that stays.</param>
public sealed record WikiGone(bool MayHoldMine = false);

/// <summary>There is no such page, and one was sent to be made without an answer: it may have been there, and somebody may have deleted it.</summary>
public sealed record WikiMadeOrNot;

/// <summary>Azure DevOps did not take it, or nothing was sent; the page is as it was.</summary>
/// <param name="Reason">Why, in words that may be shown.</param>
/// <param name="Error">The refusal of the save itself, when it says something about the token's scope; null else.</param>
/// <param name="OffersBrowser">Whether the browser may be the way: a branch that takes changes only through a pull request.</param>
/// <param name="IsUnseen">The page could not be looked at, so an earlier save without an answer may still have arrived.</param>
public sealed record WikiNotSaved(string Reason, AdoApiException? Error = null, bool OffersBrowser = false, bool IsUnseen = false);

/// <summary>It was sent, no answer came, and the page could not be read to see: the next save looks first.</summary>
public sealed record WikiSaveUnknown;

/// <summary>What became of a save.</summary>
public union WikiSaveOutcome(WikiSaved, WikiChangedMeanwhile, WikiGone, WikiMadeOrNot, WikiNotSaved, WikiSaveUnknown)
{
    /// <summary>Whether it is certain that nothing sent for this text is, or ever was, in the page. Else what was sent stays with the text.</summary>
    public bool IsNothingThere => this switch
    {
        WikiSaved => false,
        WikiChangedMeanwhile changed => !changed.MayHoldMine,
        WikiGone gone => !gone.MayHoldMine,
        WikiMadeOrNot => false,
        WikiNotSaved refused => !refused.IsUnseen,
        WikiSaveUnknown => false,
    };
}

/// <summary>The page is there.</summary>
/// <param name="Content">Its text.</param>
/// <param name="Version">Its version, or null when the answer named none.</param>
internal sealed record WikiThere(string Content, string? Version);

/// <summary>There is no such page.</summary>
internal sealed record WikiMissing;

/// <summary>It could not be read.</summary>
internal sealed record WikiUnread(AdoApiException Error);

/// <summary>A page as it is in the wiki at this moment, for what is written in it.</summary>
internal union WikiNow(WikiThere, WikiMissing, WikiUnread)
{
    public static async Task<WikiNow> ReadAsync(ActiveConnection connection, WikiPlace place, string path, CancellationToken cancellationToken)
    {
        try
        {
            var page = await connection.Wikis.GetPageToEditAsync(connection.Project, place.Wiki.Id, path, place.Branch, cancellationToken);
            return new WikiThere(page.Value.Content ?? string.Empty, page.Version);
        }
        catch (AdoApiException ex)
        {
            return ex.Kind == AdoErrorKind.NotFound ? new WikiMissing() : new WikiUnread(ex);
        }
    }
}

/// <summary>
/// Saves a page's text. It reads the page first, names the version of that very read, and only while the page still has the text
/// this one was written from. After a failure it reads the page again: nothing is ever sent a second time, or said to have
/// failed, on a guess. While a save has gone out without an answer, a page with the text from before proves nothing: somebody may
/// have put it back, and equal texts may have equal versions. The person is asked then.
/// </summary>
/// <param name="connection">The project.</param>
/// <param name="place">The wiki.</param>
/// <param name="repository">The repository's name, for a wiki made from one; null when it is not known.</param>
public sealed class WikiSave(ActiveConnection connection, WikiPlace place, string? repository)
{
    /// <summary>Saves <paramref name="draft"/>.</summary>
    /// <param name="draft">The text, what it was written from, and what was sent before without an answer.</param>
    /// <param name="comment">What changed, or null.</param>
    /// <param name="upload">Uploads the text's pictures and gives the text with their addresses; it throws when one does not go through.</param>
    /// <param name="sending">Told the content right before it goes out.</param>
    /// <param name="cancellationToken">Stops it before the save is sent, never after.</param>
    public async Task<WikiSaveOutcome> RunAsync(
        WikiDraft draft, string? comment, Func<CancellationToken, Task<string>> upload, Action<string> sending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(sending);
        return Before(draft, await LookAsync(draft.Page.Path, cancellationToken)) switch
        {
            WikiSaveOutcome ended => ended,
            From from => await SendAsync(draft.Page.Path, from, await upload(cancellationToken), comment, sending),
        };
    }

    private async Task<WikiSaveOutcome> SendAsync(string path, From from, string text, string? comment, Action<string> sending)
    {
        var content = WikiContent.ToSend(text, from.Content);
        sending(content);
        try
        {
            var saved = from.Version is { } version
                ? await connection.Wikis.SavePageAsync(connection.Project, place.Wiki.Id, path, place.Branch, content, version, comment, CancellationToken.None)
                : await connection.Wikis.CreatePageAsync(connection.Project, place.Wiki.Id, path, place.Branch, content, comment, CancellationToken.None);
            return new WikiSaved(content, from.Version is null && !saved.IsCreated);
        }
        catch (AdoApiException ex)
        {
            return After(from, content, ex, await LookAsync(path, CancellationToken.None));
        }
    }

    // The page as it is now, against what the text was written from. The texts are compared, not the versions alone: a version
    // may be another for the same text, and the same one is never taken for proof.
    private static Step Before(WikiDraft draft, WikiNow now) => now switch
    {
        WikiUnread unread => Ended(new WikiNotSaved($"Nothing was sent, because the page could not be read first. {unread.Error.Message}", IsUnseen: true)),
        WikiMissing when draft.IsNew => draft.Sent is null ? new From(string.Empty, null) : Ended(new WikiMadeOrNot()),
        WikiMissing => Ended(new WikiGone(draft.Sent is not null)),
        WikiThere { Version: null } => Ended(new WikiNotSaved("Nothing was sent: Azure DevOps did not say which version of the page there is, and without it a save could overwrite somebody's work.", IsUnseen: true)),
        WikiThere there when WikiContent.AreSame(there.Content, draft.Text) => Ended(new WikiSaved(there.Content)),

        // An earlier save arrived after all, and the text went on from it.
        WikiThere there when draft.Sent is { } sent && WikiContent.AreSame(there.Content, sent) => new From(there.Content, there.Version),
        WikiThere there when draft is { IsNew: false, Sent: null } && there.Content == draft.Base => new From(there.Content, there.Version),
        WikiThere there => Ended(new WikiChangedMeanwhile(there.Content, there.Version, draft.Sent is not null)),
    };

    private static Step Ended(WikiSaveOutcome outcome) => outcome;

    private WikiSaveOutcome After(From from, string content, AdoApiException error, WikiNow now) => now switch
    {
        WikiThere there when WikiContent.AreSame(there.Content, content) => new WikiSaved(content),
        WikiThere there when !error.WriteMayHaveArrived && from.Version is not null && there.Content == from.Content => NotSaved(error),
        WikiThere { Version: { } version } there => new WikiChangedMeanwhile(there.Content, version, error.WriteMayHaveArrived),
        WikiThere or WikiUnread => error.WriteMayHaveArrived ? new WikiSaveUnknown() : NotSaved(error),
        WikiMissing when from.Version is not null => new WikiGone(error.WriteMayHaveArrived),
        WikiMissing => error.WriteMayHaveArrived ? new WikiMadeOrNot() : NotSaved(error),
    };

    private WikiNotSaved NotSaved(AdoApiException error)
    {
        var branch = place.Branch is { } name ? $"The branch {name}{(repository is null ? string.Empty : $" of {repository}")}" : "Its branch";
        if (IsPolicy(error))
        {
            return new($"{branch} takes changes only through a pull request, so the page cannot be saved from here. The browser can make one.", OffersBrowser: true);
        }

        return error.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized
            ? new(
                $"Azure DevOps refused it. {WordText.Capital(error.SignIn.Lacks(TokenScopes.WikiEditing.Label, "you may not change this wiki"))}{(place.Wiki.IsCode ? ", or its branch takes changes only through a pull request" : string.Empty)}.",
                error,
                OffersBrowser: true)
            : new($"Azure DevOps refused it. {error.Message}", OffersBrowser: place.Wiki.IsCode);
    }

    // What a branch policy answers here is not documented: this is what a refused push says.
    private static bool IsPolicy(AdoApiException error) =>
        error.TypeKey?.Contains("Policy", StringComparison.OrdinalIgnoreCase) == true
        || error.ServerMessage?.Contains("TF402455", StringComparison.OrdinalIgnoreCase) == true;

    private Task<WikiNow> LookAsync(string path, CancellationToken cancellationToken) => WikiNow.ReadAsync(connection, place, path, cancellationToken);

    // What the text goes in place of: without a version, of nothing.
    private sealed record From(string Content, string? Version);

    private union Step(From, WikiSaveOutcome);
}
