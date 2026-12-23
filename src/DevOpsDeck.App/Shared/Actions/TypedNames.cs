using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The environments a dialog asks to type (<see cref="ActionRequest.RequiredName"/>): every one the action may take back, so
/// two production environments are both typed, as the box's label writes them: <c>Prod EU and Prod US</c>.
/// </summary>
/// <param name="Text">What is typed.</param>
/// <param name="Of">What it names (<see cref="ActionRequest.RequiredNameOf"/>): <c>environment</c>, or <see cref="Several"/>.</param>
public sealed record TypedNames(string Text, string Of)
{
    /// <summary>What <see cref="Of"/> is for several environments.</summary>
    public const string Several = "environments";

    /// <summary>The names to type, each once, in the order given; null without any.</summary>
    public static TypedNames? For(IEnumerable<string> environments)
    {
        ArgumentNullException.ThrowIfNull(environments);
        var names = environments.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 0 ? null : new TypedNames(WordText.Join(names), names.Count == 1 ? "environment" : Several);
    }

    /// <summary>What to do before Confirm enables: <c>Type the environment's name, Prod, exactly to enable Confirm.</c></summary>
    public static string Ask(string of, string name) => of == Several
        ? $"Type it exactly as written, {name}, to enable Confirm."
        : $"Type the {of}'s name, {name}, exactly to enable Confirm.";
}
