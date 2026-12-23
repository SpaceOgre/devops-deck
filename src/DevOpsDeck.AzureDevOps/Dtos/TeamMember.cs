namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A team's member (Teams - Get Team Members With Extended Properties).</summary>
/// <param name="Identity">The person or group.</param>
public sealed record TeamMember(IdentityRef? Identity);
