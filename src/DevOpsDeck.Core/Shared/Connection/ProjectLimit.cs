namespace DevOpsDeck.App.Shared.Connection;

/// <summary>How many projects of an organisation the app works with at once: each is read by itself, with the same token.</summary>
public static class ProjectLimit
{
    public const int Most = 4;
}
