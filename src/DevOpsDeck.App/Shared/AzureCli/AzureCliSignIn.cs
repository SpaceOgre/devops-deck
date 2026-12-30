using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>What trying the Azure CLI for an organisation gave: a sign-in that works, or why there is none.</summary>
public union AzureCliTry(AzureCliCredential, AzureCliProblem);

/// <summary>Makes the sign-ins with the Azure CLI, all over the app's one <see cref="IAzureCli"/>.</summary>
public sealed class AzureCliSignIn(IAzureCli cli, HttpClient http, AdoHttpOptions options, TimeProvider time, IAppLog log)
{
    private static readonly TimeSpan _tenantLimit = TimeSpan.FromSeconds(15);

    /// <summary>The sign-in of a connection to <paramref name="organization"/>, as it was saved. It asks nothing yet.</summary>
    public AzureCliCredential Create(AdoOrganization organization, Guid? tenant, Guid? person) => new(
        cli,
        organization,
        tenant,
        person,
        async (credential, cancellationToken) =>
            (await new CoreClient(new AdoHttp(http, organization, credential, options)).GetConnectionDataAsync(cancellationToken).ConfigureAwait(false)).AuthenticatedUser.Id,
        time,
        log);

    /// <summary>A transport for <paramref name="organization"/> that signs in with <paramref name="credential"/>.</summary>
    public AdoHttp CreateHttp(AdoOrganization organization, AzureCliCredential credential) => new(http, organization, credential, options);

    /// <inheritdoc cref="IAzureCli.SignInAsync"/>
    public Task<AzureCliWindow> OpenWindowAsync(AzureCliLogin login, CancellationToken cancellationToken)
    {
        log.Info("connection", "Azure CLI sign-in: a window is opened, as the person asked.");
        return cli.SignInAsync(login, cancellationToken);
    }

    /// <summary>
    /// Tries it for an organisation that is not connected this way yet: asks the organisation for its tenant, without any
    /// credential, then the Azure CLI for a token, and shows that to the organisation. The caller disposes the credential
    /// unless it saves a connection with it.
    /// </summary>
    public async Task<AzureCliTry> TryAsync(AdoOrganization organization, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organization);
        Guid? tenant;
        switch (await OrganizationTenant.AskAsync(http, organization, _tenantLimit, options.Sent, cancellationToken))
        {
            case NoEntraTenant:
                return new AzureCliProblem.NoTenant(organization.Name);
            case EntraTenant found:
                tenant = found.Id;
                break;
            case TenantNotSaid:
                tenant = null;
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }

        var credential = Create(organization, tenant, person: null);
        AzureCliProblem? problem;
        try
        {
            problem = await credential.TryAgainAsync(cancellationToken);
        }
        catch
        {
            credential.Dispose();
            throw;
        }

        if (problem is null)
        {
            return credential;
        }

        credential.Dispose();
        return problem;
    }
}
