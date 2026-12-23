namespace DevOpsDeck.Phone.Connection;

/// <summary>What the phone is connected to. Never the token: that is in the phone's secret store.</summary>
/// <param name="Organisation">The organisation's address (<c>https://dev.azure.com/{name}/</c>).</param>
/// <param name="Project">The project's name.</param>
/// <param name="ProjectId">Its id.</param>
/// <param name="Team">The team's name.</param>
/// <param name="TeamId">Its id.</param>
/// <param name="UserId">Who the token belongs to.</param>
/// <param name="UserName">Their name, as shown in Settings.</param>
public sealed record PhoneConnection(string Organisation, string Project, Guid ProjectId, string Team, Guid TeamId, Guid? UserId = null, string? UserName = null);
