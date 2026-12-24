using System.Security.Cryptography;
using System.Text;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// What a Windows toast for one notification holds, worked out without Windows: the XML (two lines of text, one Open
/// button, the click's arguments), its tag and its group. A toast with the tag and group of one still in the notification
/// centre replaces it, so a newer event about the same item replaces the older toast and a kind's summary replaces the
/// kind's last summary. The app's name and icon come from the registration, not from the XML.
/// </summary>
public static class ToastContent
{
    /// <summary>Windows' limit for a tag and a group (since Windows 10 1703; 16 before it).</summary>
    public const int MaxTagLength = 64;

    /// <summary>The longest line shown; a longer title is cut with "…" (a toast shows few lines anyway).</summary>
    public const int MaxLineLength = 200;

    /// <summary>The tag of a kind's summary.</summary>
    public const string SummaryTag = "summary";

    /// <summary>
    /// The toast's XML: the title and body lines (already in the form the setting chose), escaped; the click's arguments
    /// (<see cref="NotificationActivation.Format"/>) on the toast and on its only button, Open. <paramref name="silent"/>
    /// adds <c>&lt;audio silent="true"/&gt;</c> (only the real check uses it; the app keeps Windows' sound).
    /// </summary>
    public static string Xml(NotificationToast toast, bool silent = false)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var arguments = Escape(NotificationActivation.Format(toast));
        var xml = new StringBuilder();
        xml.Append("<toast launch=\"").Append(arguments).Append("\" activationType=\"foreground\">");
        xml.Append("<visual><binding template=\"ToastGeneric\">");
        xml.Append("<text>").Append(Escape(Line(toast.Title))).Append("</text>");
        xml.Append("<text>").Append(Escape(Line(toast.Body))).Append("</text>");
        xml.Append("</binding></visual>");
        xml.Append("<actions><action content=\"Open\" arguments=\"").Append(arguments).Append("\" activationType=\"foreground\"/></actions>");
        if (silent)
        {
            xml.Append("<audio silent=\"true\"/>");
        }

        xml.Append("</toast>");
        return xml.ToString();
    }

    /// <summary>
    /// The toast's tag: the item it is about (<c>pullrequest:4821</c>), <see cref="SummaryTag"/> for a summary (each with its
    /// project's id when that is not the first one), <c>test</c> for the test notification. Over <see cref="MaxTagLength"/> it becomes a hash of itself, so it stays one per item.
    /// </summary>
    public static string Tag(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var tag = toast.IsTest ? NotificationActivation.TestKind : toast.Item?.ToString() ?? (toast.OtherProject is { } other ? $"{SummaryTag}@{other:N}" : SummaryTag);
        return tag.Length <= MaxTagLength ? tag : Hash(tag);
    }

    /// <summary>The toast's group: the kind's name (<c>review-requested</c>), <c>test</c> for the test notification.</summary>
    public static string Group(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        return toast.IsTest ? NotificationActivation.TestKind : NotificationKinds.Name(toast.Kind);
    }

    // One line: control characters (which XML 1.0 refuses, and a toast does not show) become spaces; too long is cut.
    private static string Line(string text)
    {
        var builder = new StringBuilder(Math.Min(text.Length, MaxLineLength + 1));
        foreach (var c in text)
        {
            builder.Append(char.IsControl(c) || c is '￾' or '￿' ? ' ' : c);
        }

        var line = builder.ToString().Trim();
        if (line.Length <= MaxLineLength)
        {
            return line;
        }

        // Never cut between the two halves of a surrogate pair (an emoji).
        var cut = char.IsHighSurrogate(line[MaxLineLength - 1]) ? MaxLineLength - 1 : MaxLineLength;
        return string.Concat(line.AsSpan(0, cut), "…");
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            _ = c switch
            {
                '&' => builder.Append("&amp;"),
                '<' => builder.Append("&lt;"),
                '>' => builder.Append("&gt;"),
                '"' => builder.Append("&quot;"),
                '\'' => builder.Append("&apos;"),
                _ => builder.Append(c),
            };
        }

        return builder.ToString();
    }

    private static string Hash(string tag) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tag)))[..MaxTagLength];
}
