namespace DevOpsDeck.Phone;

/// <summary>What the app says about its lock: the same while connecting, in Settings and on the lock. It has to stay what the app does.</summary>
public static class LockWords
{
    /// <summary>The switch.</summary>
    public static string Ask(PhoneOs os) => $"Ask for {os.Proof}";

    /// <summary>Under the switch while it is on: when it asks, and nothing more.</summary>
    public static string On(PhoneOs os) => os.TellsWhetherLocked
        ? "When you open the app, and when you have been away for more than a minute."
        : "When you open the app, and each time you come back to it.";

    /// <summary>Under it while it is off: what that risks. The rest is behind <see cref="How"/>.</summary>
    public const string Off = "Off: anyone who holds your unlocked phone can read and change things in your name.";

    public const string Hide = "Recent apps shows an empty picture, and screenshots of the app are blocked.";

    public const string Locked = "Locked";

    /// <summary>Under "Locked".</summary>
    public static string HowToOpen(PhoneOs os) => $"Use {os.Given} to open it";

    public const string How = "How the lock and the token work";

    /// <summary>Behind <see cref="How"/>, a paragraph each.</summary>
    public static IReadOnlyList<string> Explained(PhoneOs os) =>
    [
        "With the lock off, anyone who holds your unlocked phone can read what your token can read: code, pull requests and work items. As far as the token may, they can also, in your name:\n"
            + "• comment, like comments, react to them, add images and change your comments\n"
            + "• change the status and the texts of work items, which are the whole team's\n"
            + "• vote on pull requests, change their descriptions, add images to them, cancel auto-complete and publish your drafts, if you turned that on",
        $"These ask for {os.Given} every time, also with the lock off:\n"
            + "• approving or rejecting a deployment\n"
            + "• turning on Start deployments, starting each deployment and creating a tag\n"
            + "• setting auto-complete\n"
            + "• approving a pull request, or publishing a draft, that can merge by it",
        os.TellsWhetherLocked
            ? $"The app also asks within the minute when it sees that the phone was locked meanwhile, and whenever {os.Name} had stopped the app."
            : $"{os.Name} does not say whether the phone was locked meanwhile, so the app asks each time you come back to it.",
        $"The token is stored encrypted, and {os.Name} decrypts it only while the phone is unlocked. While the app runs, the token is in the phone's memory too.",
        "The lock closes the app's screens. It is not what encrypts the token.",
        "If you lose the phone, revoke the token in the browser. It then stops working everywhere.",
    ];

    /// <summary>What is under the switch.</summary>
    public static string Under(bool isOn, PhoneOs os) => isOn ? On(os) : Off;

    /// <summary>What is under "Remember the lists".</summary>
    public static string UnderLists(bool isOn, PhoneOs os) => isOn
        ? "Starts faster, and keeps texts you have not sent and which files you viewed."
        : $"Off: the app starts empty. If {os.Name} stops it, it forgets unsent texts, viewed files, and which changes may have been sent, deployments and tags aside.";
}
