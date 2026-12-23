using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>Invented profiles for the profile editor's tests, for the connection <c>SampleConnection</c> saves.</summary>
internal static class ProfileSamples
{
    public const string Organization = "https://dev.azure.com/sample-org";

    public const string Project = "Sample Project";

    public const string Team = "Sample Project Team";

    /// <summary>
    /// A profile with a comment, a section no form knows (<c>futureSection</c>), an older-form environment field
    /// (<c>runTag</c>), environments and a merge queue; no deployments and no versioning.
    /// </summary>
    public const string Small = """
        {
          // Kept while the profile is edited as text.
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "futureSection": { "keep": [1, 2], "note": "a later version reads this" },
          "environments": [
            { "name": "Test", "colour": "#E07B39", "workItemField": "Custom.OnTest", "runTag": "deployed-test" },
            { "name": "Prod", "production": true }
          ],
          "mergeQueue": { "statusContext": "release-train/position" }
        }
        """;

    /// <summary>The draft's context for the sample connection; <paramref name="token"/> is the saved token it refuses.</summary>
    public static ProfileDraftContext Context(string token = "sample-token-0123456789") =>
        new(AdoOrganization.Parse(Organization), Project, Team, text => text.Contains(token, StringComparison.Ordinal));

    public static ProfileDraft Draft(string text = Small, bool isApplied = true) => new(text, Context(), isApplied);
}
