namespace DevOpsDeck.Phone.Updates;

/// <summary>
/// The card about a new version on a list. It never moves what is being read: it is there when the list is made, and comes
/// in later only when the list is shown at its top; else it waits for the next time.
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

    /// <summary>The list is shown again. True when the card came in now.</summary>
    /// <param name="isAtTop">The list is not scrolled.</param>
    public bool Opened(bool isAtTop)
    {
        if (!isAtTop || Offer is not null || _updates.Card is not { } card)
        {
            return false;
        }

        Offer = card;
        return true;
    }

    /// <summary>Its cross was tapped: gone for this version.</summary>
    public void PutAway()
    {
        _updates.PutAway();
        Offer = null;
    }
}
