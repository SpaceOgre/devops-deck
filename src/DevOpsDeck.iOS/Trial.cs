using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Fixtures;
using Microsoft.Data.Sqlite;

namespace DevOpsDeck.PhoneUi;

/// <summary>What the trial was started with.</summary>
/// <param name="Fixtures">The folder with the invented answers.</param>
/// <param name="Folder">Where the app may write.</param>
/// <param name="Screen">The screen to start on: a work item's number or "samples"; anything else is My work.</param>
/// <param name="System">The system's name and version.</param>
/// <param name="Landscape">Turn the screen on its side once something is shown.</param>
internal sealed record TrialStart(string Fixtures, string Folder, string? Screen, string System, bool Landscape);

/// <summary>The trial's state: the phone app of <c>DevOpsDeck.Phone</c> on the invented Azure DevOps.</summary>
internal static class Trial
{
    internal static TrialStart Start { get; set; } = null!;

    /// <summary>Raised when the first screen has its content.</summary>
    internal static event Action? Ready;

    /// <summary>
    /// The app, connected to the invented organisation. Its network answers from files and its token is a fixed word kept
    /// in memory: nothing leaves the phone and nothing of a real token is ever asked for.
    /// </summary>
    internal static async Task<PhoneApp> OpenAsync(TrialStart start)
    {
        var invented = InventedAzureDevOps.Open(start.Fixtures);
        // Each start is the first one: the token is kept in memory only, and settings that outlived it would ask for another.
        var folder = Path.Combine(start.Folder, "app");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        var app = new PhoneApp(new PhoneEnvironment(folder, new InMemorySecretStore(), invented.Time, () => invented.Network, "trial")
        {
            Invented = (invented.Connection, InventedAzureDevOps.Token),
            SystemName = start.System,
        });
        await app.StartAsync();
        return app;
    }

    /// <summary>
    /// What the trial is there to find out and cannot be seen on a screen by itself, each as a line. The workflow reads
    /// them from <c>ready.txt</c>.
    /// </summary>
    internal static IReadOnlyList<string> Checks(TrialStart start)
    {
        var lines = new List<string>
        {
            start.System,
            $".NET {Environment.Version}, code made at run time: {(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled ? "yes" : "no")}",
        };
        try
        {
            using var database = new SqliteConnection("Data Source=:memory:");
            database.Open();
            using var command = database.CreateCommand();
            command.CommandText = "select sqlite_version()";
            lines.Add($"SQLite {command.ExecuteScalar()}");
        }
#pragma warning disable CA1031 // A trial: whatever fails here is what it looks for.
        catch (Exception e)
#pragma warning restore CA1031
        {
            lines.Add($"SQLite failed: {e.GetType().Name}: {e.Message}");
        }

        return lines;
    }

    /// <summary>Says that the screen is there, for the workflow that waits to take its picture.</summary>
    internal static void Shown(IEnumerable<string> lines)
    {
        File.WriteAllLines(Path.Combine(Start.Folder, "ready.txt"), lines);
        Ready?.Invoke();
    }

    /// <summary>Invented, for what no invented work item holds: a diagram, coloured code and a table.</summary>
    internal const string Samples = """
        ## A diagram

        ```mermaid
        flowchart TD
            A[Order placed] --> B{In stock?}
            B -- yes --> C[Pack it]
            B -- no --> D[Order more]
            D --> C
            C --> E[Send it]
        ```

        ## Code

        ```csharp
        // Retries with a budget per tenant.
        public async Task<bool> SendAsync(Order order, int attempts = 3)
        {
            for (var i = 0; i < attempts; i++)
            {
                if (await _queue.TrySendAsync(order)) return true;
            }
            return false;
        }
        ```

        ## A table and a list

        | Export | Rows | Time |
        |---|---:|---:|
        | Month | 1 240 | 3 s |
        | Year | 14 880 | 21 s |

        - [x] Signs: → ✓ ✗ … åäö 🎉
        - [ ] A [link](https://example.invalid) that is not opened
        """;
}
