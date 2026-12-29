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

/// <summary>The Azure CLI on this computer, asked for one thing: a token for Azure DevOps.</summary>
public interface IAzureCli
{
    /// <summary>
    /// Asks for a token of the person who is signed in to it, for <paramref name="tenant"/> when it is known. It may take
    /// many seconds, never works on the caller's thread and throws only when it was cancelled.
    /// </summary>
    Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken);
}

/// <summary>A computer without the Azure CLI: fixture mode and the tests, which never start it.</summary>
public sealed class NoAzureCli : IAzureCli
{
    public Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken) =>
        Task.FromResult<AzureCliAnswer>(new AzureCliProblem.NotInstalled());
}
