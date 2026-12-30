using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.PhoneUi.Controls;
using Microsoft.Data.Sqlite;

namespace DevOpsDeck.PhoneUi;

/// <summary>What the trial was started with.</summary>
/// <param name="Fixtures">The folder with the invented answers.</param>
/// <param name="Folder">Where the app may write.</param>
/// <param name="Screen">The screen to start on: a name that the workflow asks by; anything else is My work.</param>
/// <param name="System">The system's name and version.</param>
/// <param name="Landscape">Turn the screen on its side once something is shown.</param>
internal sealed record TrialStart(string Fixtures, string Folder, string? Screen, string System, bool Landscape);

/// <summary>The trial's state: the phone app on the invented Azure DevOps.</summary>
internal static class Trial
{
    internal static TrialStart Start { get; set; } = null!;

    /// <summary>Raised when the first screen has its content.</summary>
    internal static event Action? Ready;

    /// <summary>
    /// The app of <c>DevOpsDeck.Phone</c>, connected to the invented organisation. Its network answers from files and its
    /// token is a fixed word kept in memory: nothing leaves the phone and nothing of a real token is ever asked for. It
    /// goes on to the screen that was asked for, once the shared screens are there.
    /// </summary>
    internal static Phone.PhoneApp Open(TrialStart start)
    {
        var invented = InventedAzureDevOps.Open(start.Fixtures);

        // Each start is the first one: the token is kept in memory only, and settings that outlived it would ask for another.
        var folder = Path.Combine(start.Folder, "app");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        var app = new Phone.PhoneApp(new PhoneEnvironment(folder, new InMemorySecretStore(), invented.Time, () => invented.Network, "trial")
        {
            Invented = (invented.Connection, InventedAzureDevOps.Token),
            Os = IosPhone.Os(),
            SystemName = start.System,
            WhyNotAsk = IosPhone.WhyNotAsk,
            MakeSmaller = IosPhotos.Run,
        });
        Dispatcher.UIThread.Post(() => _ = GoAsync(app, start));
        return app;
    }

    private static async Task GoAsync(Phone.PhoneApp app, TrialStart start)
    {
        try
        {
            await app.StartAsync();
            AgeText.Run(true);
            if (app.Session is null)
            {
                Shown(["FAILED: the invented connection did not open"]);
                return;
            }

            // Only a view in a window can be turned on its side, and the data may be read before there is one.
            while (Shell.Current is not { } shell || TopLevel.GetTopLevel(shell) is null)
            {
                await Task.Delay(100);
            }

            if (start.Screen == "token")
            {
                app.PasteNewToken();
            }
            else
            {
                Go(app.Navigation, start.Screen);
            }

            Shown(Checks(start));
        }
#pragma warning disable CA1031 // A trial: whatever fails here is what it looks for.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Shown([$"FAILED: {e}"]);
        }
    }

    // The names the workflow asks by; anything else is My work.
    private static void Go(Navigation navigation, string? screen)
    {
        var (name, id) = screen?.Split(':') is [var first, var number] ? (first, int.Parse(number, CultureInfo.InvariantCulture)) : (screen, 0);
        switch (name)
        {
            case "sprints":
                navigation.Go(Place.Sprints);
                break;
            case "pullrequests":
                navigation.Go(Place.PullRequests);
                break;
            case "pipelines":
                navigation.Go(Place.Pipelines);
                break;
            case "code":
                navigation.Go(Place.Code);
                break;
            case "item":
                navigation.Push(new WorkItemScreen(id));
                break;
            case "pr":
                navigation.Push(new PullRequestScreen(id));
                break;
            case "run":
                navigation.Push(new RunScreen(id));
                break;
            case "settings":
                navigation.Push(new SettingsScreen());
                break;
            case "about":
                navigation.Push(new AboutScreen());
                break;
        }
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
            $"Can ask who you are: {(IosLock.IsPossible ? "yes" : "no")}, {IosLock.Kind}; text size {IosWindow.FontScale.ToString(CultureInfo.InvariantCulture)}",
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
}
