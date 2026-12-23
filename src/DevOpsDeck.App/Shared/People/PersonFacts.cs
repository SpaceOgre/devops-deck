namespace DevOpsDeck.App.Shared.People;

/// <summary>What a person's card shows beyond the name (<see cref="IAvatarSource.Facts"/>).</summary>
/// <param name="SignInName">The sign-in name an answer the app already read carried for the person, or null.</param>
/// <param name="IsMe">Whether it is the signed-in user.</param>
public sealed record PersonFacts(string? SignInName, bool IsMe)
{
    /// <summary>Nothing known beyond the name.</summary>
    public static readonly PersonFacts None = new(null, false);
}
