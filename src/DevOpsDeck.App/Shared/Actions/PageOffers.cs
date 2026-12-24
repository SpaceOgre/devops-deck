using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>What the notice adds after a page opened in the browser (<c>AddLinkedProject</c>).</summary>
/// <param name="What">What the page shows, as people write it: <c>!6101</c>.</param>
/// <param name="Note">A sentence after "Opened … in the browser."</param>
/// <param name="FollowUp">The notice's button, or null.</param>
public sealed record PageOffer(string What, string Note, ActionFollowUp? FollowUp);

/// <summary>What the pipeline's notice offers after a page opened in the browser, whichever way it was opened.</summary>
public sealed partial class PageOffers(ActionPipeline actions) : ObservableObject
{
    /// <summary>What a pressed offer is doing ("Adding “Billing Engine”…"), said where a send says it; null: nothing. Other actions go on.</summary>
    [ObservableProperty]
    public partial string? Doing { get; set; }

    /// <summary>What a page's notice adds, or null for nothing (<c>AddLinkedProject.Of</c>). Null: never (tests).</summary>
    public Func<Uri, PageOffer?>? Find { get; set; }

    /// <summary>
    /// Opens an address clicked in a text or pasted: with no notice, as the browser shows it itself, unless
    /// <see cref="Find"/> has something to add. An open dialog or a send is never in its way,
    /// and an Undo still offered is not replaced: the page then opens with no notice too.
    /// </summary>
    public Task OpenAsync(Uri page, Func<Uri, Task<bool>> open)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(open);
        return !actions.IsBusy && !actions.PendingUndos.Any(u => u.Kept is null) && Find?.Invoke(page) is { } offer
            ? actions.RunAsync(ActionRequest.OpenInBrowser(offer.What, "the item's", page, open) with { Name = "open-linked-page" })
            : open(page);
    }

    /// <summary>The result of <paramref name="action"/> with the offer for the page it opened, if any.</summary>
    internal ActionResult AddTo(ActionResult result, ActionRequest action) =>
        action.Page is { } page && Find?.Invoke(page) is { } offer
            ? result with { Message = $"{result.Message} {offer.Note}", FollowUp = offer.FollowUp }
            : result;
}
