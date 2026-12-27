namespace DevOpsDeck.Phone.Updates;

/// <summary>
/// The card about a new version on a list. It never moves what is being read: it is there when the list is made, and comes
/// or goes later only while the list is at its top; else it waits for the next time. A card that only names another version
/// takes the old one's place at once.
/// </summary>
public sealed class NewsCard
{
    private readonly PhoneUpdates _updates;

    public NewsCard(PhoneUpdates updates)
    {
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        Offer = updates.Card;
    }

    /// <summary>The version the card names, or null for no card.</summary>
    public PhoneOffer? Offer { get; private set; }

    /// <summary>The list is drawn or returned to. True when the card changed.</summary>
    /// <param name="isAtTop">The list is not scrolled.</param>
    public bool Opened(bool isAtTop)
    {
        var card = _updates.Card;
        if (card?.Version == Offer?.Version || (!isAtTop && (card is null || Offer is null)))
        {
            return false;
        }

        Offer = card;
        return true;
    }

    /// <summary>Its cross was tapped: gone for this version.</summary>
    public void PutAway()
    {
        if (Offer is { } named)
        {
            _updates.PutAway(named.Version);
            Offer = null;
        }
    }
}
