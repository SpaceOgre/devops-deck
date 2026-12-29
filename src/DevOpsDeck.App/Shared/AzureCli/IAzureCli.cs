using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>A token the Azure CLI gave, with when it ends. It is only ever in memory.</summary>
/// <param name="value">The token.</param>
/// <param name="expires">When it ends.</param>
public sealed class AzureCliToken(string value, DateTimeOffset expires)
{
    public string Value { get; } = value;

    public DateTimeOffset Expires { get; } = expires;

    /// <summary>Never shows the token.</summary>
    public override string ToString() => "AzureCliToken(***)";
}

/// <summary>What asking the Azure CLI for a token gave.</summary>
public union AzureCliAnswer(AzureCliToken, AzureCliProblem);

/// <summary>What became of the window in which the person signs in to the Azure CLI.</summary>
public enum AzureCliWindow
{
    /// <summary>It was open and has closed. Whether anybody signed in is not known: ask for a token.</summary>
    Closed,

    /// <summary>It is open, and its end cannot be seen: the person says when.</summary>
    EndNotSeen,

    /// <summary>None could be opened.</summary>
    NotOpened,
}

/// <summary>The Azure CLI on this computer: a token for Azure DevOps, and the window in which a person signs in to it.</summary>
public interface IAzureCli
{
    /// <summary>
    /// Asks for a token of the person who is signed in to it, for <paramref name="tenant"/> when it is known. It may take
    /// many seconds, never works on the caller's thread and throws only when it was cancelled.
    /// </summary>
    Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a window that signs the person in to it, and waits until that window has closed. Only ever on the person's own
    /// press. Nothing of the window is read. Cancelled, it stops waiting and throws: the window stays as it is.
    /// </summary>
    Task<AzureCliWindow> SignInAsync(AzureCliLogin login, CancellationToken cancellationToken);
}

/// <summary>A computer without the Azure CLI: fixture mode and the tests, which never start it.</summary>
public sealed class NoAzureCli : IAzureCli
{
    public Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken) =>
        Task.FromResult<AzureCliAnswer>(new AzureCliProblem.NotInstalled());

    public Task<AzureCliWindow> SignInAsync(AzureCliLogin login, CancellationToken cancellationToken) => Task.FromResult(AzureCliWindow.NotOpened);
}
