namespace DevOpsDeck.App.Shared.Connection;

/// <summary>A project or team to pick from.</summary>
public sealed record ConnectOption(Guid Id, string Name)
{
    public override string ToString() => Name;
}
