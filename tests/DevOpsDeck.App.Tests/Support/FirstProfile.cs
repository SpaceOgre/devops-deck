using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Applying a profile to the first project, for the tests that have one project or mean that one.</summary>
internal static class FirstProfile
{
    extension(ConnectionService connection)
    {
        /// <summary><see cref="ConnectionService.ApplyProfile"/> for the first project.</summary>
        public bool ApplyProfile(ConnectionProfile profile, string? document) =>
            connection.Primary is { } first && connection.ApplyProfile(first.Key, profile, document);
    }
}
