using System.Diagnostics.CodeAnalysis;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// What a click on a toast asks for: the notification's kind and the item it is about, nothing else. A toast carries this
/// as its arguments (<see cref="Format"/>: <c>kind=review-requested&amp;item=pullrequest:4821</c>), Windows hands them
/// back through the COM activator, and <see cref="TryParse"/> reads them again as untrusted text: anything that is not
/// exactly this shape opens nothing. No title, no text and no address ever travels in them, so a click can only open an
/// item by id (or a kind's page, for a summary).
/// </summary>
/// <param name="Kind">The kind; null for the test notification, which opens nothing.</param>
/// <param name="Item">The item to open beside the page; null for a summary (its kind's page) or the test.</param>
public sealed record NotificationActivation(NotificationKind? Kind, ItemRef? Item)
{
    /// <summary>The longest argument string read; anything longer is refused unread.</summary>
    public const int MaxLength = 200;

    /// <summary>The kind word of the test notification.</summary>
    public const string TestKind = "test";

    private const int MaxItemKind = 32;
    private const int MaxItemId = 64;

    /// <summary>Whether it is the test notification's (opens nothing, only brings the window forward).</summary>
    public bool IsTest => Kind is null;

    /// <summary>The arguments a toast for <paramref name="toast"/> carries.</summary>
    public static string Format(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        if (toast.IsTest)
        {
            return $"kind={TestKind}";
        }

        var kind = $"kind={NotificationKinds.Name(toast.Kind)}";
        return toast.Item is { } item && IsValidItem(item) ? $"{kind}&item={item}" : kind;
    }

    /// <summary>
    /// Reads arguments handed back by Windows: exactly <c>kind=…</c> and optionally <c>&amp;item=kind:id</c>, each once, a
    /// known kind (or <c>test</c>, without an item), an item kind of lower-case letters and an id of letters, digits and
    /// dashes, all within <see cref="MaxLength"/>. False for anything else.
    /// </summary>
    public static bool TryParse(string? arguments, [NotNullWhen(true)] out NotificationActivation? activation)
    {
        activation = null;
        if (string.IsNullOrEmpty(arguments) || arguments.Length > MaxLength)
        {
            return false;
        }

        string? kindText = null;
        string? itemText = null;
        foreach (var part in arguments.Split('&'))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                return false;
            }

            var name = part[..equals];
            var value = part[(equals + 1)..];
            switch (name)
            {
                case "kind" when kindText is null:
                    kindText = value;
                    break;
                case "item" when itemText is null:
                    itemText = value;
                    break;
                default:
                    // An unknown field, or one given twice.
                    return false;
            }
        }

        if (kindText is null)
        {
            return false;
        }

        if (string.Equals(kindText, TestKind, StringComparison.Ordinal))
        {
            if (itemText is not null)
            {
                return false;
            }

            activation = new NotificationActivation(null, null);
            return true;
        }

        if (!NotificationKinds.TryParse(kindText, out var kind))
        {
            return false;
        }

        ItemRef? item = null;
        if (itemText is not null)
        {
            if (!ItemRef.TryParse(itemText, out var parsed) || !IsValidItem(parsed) || !string.Equals(parsed.ToString(), itemText, StringComparison.Ordinal))
            {
                return false;
            }

            item = parsed;
        }

        activation = new NotificationActivation(kind, item);
        return true;
    }

    // An item kind of lower-case letters, an id of ASCII letters, digits and dashes (every kind's ids: numbers and GUIDs).
    private static bool IsValidItem(ItemRef item) =>
        item.Kind.Length is > 0 and <= MaxItemKind
        && item.Kind.All(c => c is >= 'a' and <= 'z')
        && item.Id.Length is > 0 and <= MaxItemId
        && item.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
