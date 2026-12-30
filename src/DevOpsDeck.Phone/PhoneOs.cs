namespace DevOpsDeck.Phone;

/// <summary>What the texts call the phone's system. Each app gives its own: no shared text names a system by itself.</summary>
/// <param name="Name">"Android".</param>
/// <param name="Clearing">What removes all the app has, as the end of a sentence: "clear the storage of this app in Android's settings".</param>
public sealed record PhoneOs(string Name, string Clearing);

/// <summary>Why the phone cannot ask who you are, which only its app knows. Where it can, there is none of these.</summary>
public abstract record CannotAsk
{
    private CannotAsk()
    {
    }

    /// <summary>Why something that asks first is not done.</summary>
    /// <param name="when">When the app asks: "before each answer".</param>
    /// <param name="instead">What can be done instead ("answer in the browser"), when something can.</param>
    internal abstract string Refusal(string when, string? instead);

    /// <summary>What the locked app says when it can no longer ask.</summary>
    internal abstract string Locked { get; }

    /// <summary>The phone has nothing to ask with.</summary>
    /// <param name="Settings">Where one is set, in the system's words: "Android's settings".</param>
    public sealed record NoLockSet(string Settings) : CannotAsk
    {
        internal override string Refusal(string when, string? instead) =>
            $"This phone has no screen lock, and the app asks who you are {when}. Set one in {Settings}{(instead is null ? " first" : $", or {instead}")}.";

        internal override string Locked => "The app is locked, and this phone has no fingerprint or screen lock any more. "
            + $"Set one in {Settings} and open the app again, or remove everything and connect anew.";
    }

    /// <summary>This version of the app has no way to ask yet.</summary>
    public sealed record NotBuilt : CannotAsk
    {
        internal override string Refusal(string when, string? instead) =>
            $"This version cannot ask who you are yet, which the app does {when}.{(instead is null ? string.Empty : $" You can {instead}.")}";

        internal override string Locked => "The app is locked, and this version cannot ask who you are yet. Remove everything and connect anew.";
    }
}
