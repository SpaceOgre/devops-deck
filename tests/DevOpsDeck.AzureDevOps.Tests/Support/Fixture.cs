namespace DevOpsDeck.AzureDevOps.Tests.Support;

/// <summary>Reads the synthetic responses under <c>Fixtures/</c> (copied next to the test assembly).</summary>
internal static class Fixture
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
