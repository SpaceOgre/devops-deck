using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>The saved connection to <see cref="SampleJson"/>'s organisation, as a previous run would leave it.</summary>
internal static class SampleConnection
{
    public static readonly Guid ProjectId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000101");

    public static readonly Guid TeamId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000202");

    /// <summary>Saves sample-org / Sample Project / Sample Project Team and, unless null, its token.</summary>
    public static void Seed(TestServices test, string? token = SampleJson.Token, string? signedInAs = "Test User")
    {
        ArgumentNullException.ThrowIfNull(test);
        test.Services.Settings.Save(new AppSettings(Connection: new SavedConnection(
            "https://dev.azure.com/sample-org/", "Sample Project", ProjectId, "Sample Project Team", TeamId, signedInAs)));
        if (token is not null)
        {
            test.Secrets.Write("pat/sample-org", token);
        }
    }
}
