using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>The organisations' access tokens in the secret store, for <see cref="ConnectionService"/>.</summary>
internal sealed class StoredTokens(ISecretStore secrets, IAppLog log)
{
    /// <summary>The token, or null when there is none or the store cannot be read.</summary>
    public string? Read(AdoOrganization organization)
    {
        try
        {
            return secrets.Read(ConnectionService.SecretKey(organization)) is { Length: > 0 } token ? token : null;
        }
        catch (SecretStoreException)
        {
            return null;
        }
    }

    /// <summary>Removes the token; false when the store refused.</summary>
    public bool Remove(AdoOrganization organization)
    {
        try
        {
            secrets.Delete(ConnectionService.SecretKey(organization));
            return true;
        }
        catch (SecretStoreException)
        {
            return false;
        }
    }

    /// <summary>
    /// The connection was not saved: the token there was before is put back, and without one nothing would ever read or remove
    /// the one that was written. Never throws: why the save failed is what to tell.
    /// </summary>
    public void PutBack(AdoOrganization organization, string? before)
    {
        try
        {
            if (before is null)
            {
                secrets.Delete(ConnectionService.SecretKey(organization));
            }
            else
            {
                secrets.Write(ConnectionService.SecretKey(organization), before);
            }
        }
        catch (SecretStoreException)
        {
            log.Warning("connection", "The token of a connection that was not saved could not be removed from the secret store.");
        }
    }
}
