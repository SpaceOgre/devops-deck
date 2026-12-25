using DevOpsDeck.Phone;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the banner over lists adds to what went wrong.</summary>
internal static class ListWords
{
    /// <param name="trouble">What went wrong.</param>
    /// <param name="at">From when what is shown is, or null without any.</param>
    internal static string? Beside(Trouble trouble, string? at) => trouble.Kind switch
    {
        TroubleKind.NoNetwork when at is not null => $"These lists are from {at}. Descriptions, comments, changes and files need a network.",
        TroubleKind.NoNetwork => "Pull down to try again.",
        TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
    };
}
