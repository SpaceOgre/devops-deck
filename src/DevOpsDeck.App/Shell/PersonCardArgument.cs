using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// <c>--action person-card[:&lt;name&gt;]</c>: opens a person's card as a click would, for a screenshot. Without a name, the
/// first person mention shown; with one, the first person mention of that person (<c>@Noor Sample</c>, the name without
/// case), else the first avatar of that name that opens a card where it is (not in a list row). <c>avatar:&lt;name&gt;</c>
/// looks at avatars only (a reviewer's card when the description also mentions them).
/// </summary>
internal static class PersonCardArgument
{
    public static async Task<bool> OpenAsync(Window window, string? name)
    {
        ArgumentNullException.ThrowIfNull(window);
        var shown = window.GetVisualDescendants().Where(v => v.IsEffectivelyVisible).ToList();
        const string avatarOnly = "avatar:";
        var avatars = name?.StartsWith(avatarOnly, StringComparison.OrdinalIgnoreCase) == true;
        if (avatars)
        {
            name = name![avatarOnly.Length..];
        }

        var mention = avatars ? null : shown.OfType<PersonMention>().FirstOrDefault(m =>
            string.IsNullOrWhiteSpace(name)
            || string.Equals(m.Person?.Person.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)
            || (m.Person is null && string.Equals(name.Trim(), "unknown", StringComparison.OrdinalIgnoreCase)));
        if (mention is not null)
        {
            await IntoViewAsync(mention);
            return PersonCard.Open(mention, mention.Person?.Person, mention.Id) is not null;
        }

        var avatar = shown.OfType<Avatar>().FirstOrDefault(a =>
            a.OpensCardHere && string.Equals(a.Person?.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (avatar?.Person is not { } person)
        {
            return false;
        }

        await IntoViewAsync(avatar);
        return PersonCard.Open(avatar, person) is not null;
    }

    // As a click finds it: scrolled into view and laid out, so the card is placed beside it.
    private static async Task IntoViewAsync(Control anchor)
    {
        anchor.BringIntoView();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}
