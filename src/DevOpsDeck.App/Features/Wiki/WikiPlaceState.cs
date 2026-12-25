using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>What is known of the wiki, on its branch, that a text kept here is of.</summary>
public enum WikiPlaceState
{
    /// <summary>The project shows it.</summary>
    Shown,

    /// <summary>The project's wikis are read, and it is not among them.</summary>
    Gone,

    /// <summary>The wikis may not be read, so nothing is known of it.</summary>
    Refused,

    /// <summary>The wikis are not read, or could not be, so nothing is known of it.</summary>
    Unread,
}

/// <summary>The words for a text whose wiki is not shown.</summary>
internal static class WikiPlaceStates
{
    public static WikiPlaceState Of(WikiPlace place, IReadOnlyCollection<WikiPlace> places, WikiLists? lists) =>
        places.Contains(place) ? WikiPlaceState.Shown
        : places.Count > 0 || lists?.Value is not null ? WikiPlaceState.Gone
        : lists?.IsRefused == true ? WikiPlaceState.Refused
        : WikiPlaceState.Unread;

#pragma warning disable CS8524 // A number that is none of the names.
    /// <summary>What is said over the text; null while its wiki is shown.</summary>
    public static WikiEditorNote? Note(this WikiPlaceState state) => state switch
    {
        WikiPlaceState.Shown => null,
        WikiPlaceState.Gone => new("The wiki of this text is not shown any more", "It, or its branch, was taken away. Your text is still here: Save lets you put it on another page."),
        WikiPlaceState.Refused => new(
            "The wikis may not be read now",
            $"Azure DevOps refused them: the token needs {TokenScopes.Wiki.Label}, or you may not see them. Your text is still here, and can be saved once they are shown again."),
        WikiPlaceState.Unread => new("The wikis are not read", "Your text is still here, and can be saved once they are. F5 on the Wiki page asks again."),
    };
#pragma warning restore CS8524
}
