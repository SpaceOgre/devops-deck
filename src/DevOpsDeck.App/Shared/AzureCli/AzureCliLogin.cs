namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Signing in to the Azure CLI: what the window that the person opens runs, and the same as text to copy. Constants and a
/// tenant that was parsed as a <see cref="Guid"/>, nothing else.
/// </summary>
/// <param name="Tenant">The tenant to sign in to; null: any.</param>
public sealed record AzureCliLogin(Guid? Tenant)
{
    /// <summary>
    /// What follows <c>az</c>. Without a subscription the Azure CLI signs nobody in unless told to, and Azure DevOps needs none.
    /// </summary>
    public IReadOnlyList<string> Arguments => Tenant is { } tenant
        ? ["login", "--allow-no-subscriptions", "--tenant", tenant.ToString("D")]
        : ["login", "--allow-no-subscriptions"];

    /// <summary>All of it, for a terminal.</summary>
    public string Command => $"az {string.Join(' ', Arguments)}";
}
