using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Support;

internal static class Answers
{
    /// <summary>Android asked, and knew who it is.</summary>
    internal static Task UnlockAsync(this PhoneApp app) => app.UnlockAsync(() => Task.FromResult(true));

    /// <summary>What Android keeps of the screens, of no project.</summary>
    internal static string Save(this Navigation navigation) => navigation.Save(null);

    internal static void Restore(this Navigation navigation, string? saved) => navigation.Restore(saved, null);
}

/// <summary>The whole app without its screens, on the invented organisation, with a folder and a secret store of its own.</summary>
internal sealed class InventedApp : IDisposable
{
    internal const string Address = "https://dev.azure.com/fabrikam-sample";

    private readonly Func<HttpMessageHandler, HttpMessageHandler>? _network;
    private readonly Func<PhoneEnvironment, PhoneEnvironment>? _environment;
    private readonly List<PhoneApp> _stopped = [];

    /// <param name="startsConnected">The first start has a connection.</param>
    /// <param name="secrets">Around the store of a real build, which has room for one token.</param>
    /// <param name="network">Around the invented network.</param>
    /// <param name="environment">What the phone gives the app, changed.</param>
    /// <param name="fixtures">Which invented organisation.</param>
    public InventedApp(bool startsConnected = false, Func<ISecretStore, ISecretStore>? secrets = null, Func<HttpMessageHandler, HttpMessageHandler>? network = null, Func<PhoneEnvironment, PhoneEnvironment>? environment = null, string fixtures = "default")
    {
        _environment = environment;
        Folder = Path.Combine(Path.GetTempPath(), $"devopsdeck-phone-{Guid.NewGuid():N}");
        Invented = InventedAzureDevOps.Open(Path.Combine(AppContext.BaseDirectory, "fixtures", fixtures));
        var store = new TokenStore(TokenFile, Keys);
        Secrets = secrets?.Invoke(store) ?? store;
        _network = network;
        First = startsConnected ? (Invented.Connection, InventedAzureDevOps.Token) : null;
        App = Start();
    }

    public InventedAzureDevOps Invented { get; }

    public string Folder { get; }

    public ISecretStore Secrets { get; }

    public InventedKeys Keys { get; } = new();

    public string TokenFile => Folder + "-token";

    /// <summary>Whether there is a token on the phone, for whatever organisation.</summary>
    public bool HasToken => File.Exists(TokenFile);

    public PhoneApp App { get; private set; }

    /// <summary>What the phone says for the lock: null when it does not say.</summary>
    public PhoneMoment? Moment { get; set; } = new(TimeSpan.FromHours(5), TimeSpan.FromHours(2), TimeSpan.FromHours(4), IsClosed: false);

    /// <summary>The phone has a screen lock to ask for.</summary>
    public bool HasScreenLock { get; set; } = true;

    /// <summary>The words of the Android app, which these tests read the app's texts with.</summary>
    internal static PhoneOs Android { get; } = new("Android", "clear the storage of this app in Android's settings");

    internal static CannotAsk NoLock { get; } = new CannotAsk.NoLockSet("Android's settings");

    /// <summary>What the phone does with a photo that is too large, or lies.</summary>
    public MakeSmaller MakeSmaller { get; set; } = static (_, _, _) => new PhotoNotOpened();

    private (PhoneConnection, string)? First { get; }

    /// <summary>The phone's own clock goes on, awake.</summary>
    public void Wait(double seconds) => Moment = Moment! with { SinceBoot = Moment.SinceBoot + TimeSpan.FromSeconds(seconds) };

    /// <summary>Android stopped the app, and it is opened again.</summary>
    public PhoneApp Again()
    {
        App.Dispose();

        // A stopped app writes nothing more: what it was writing is not in the way of what the next one reads.
        App.Unsure.InUse.Wait();
        _stopped.Add(App);
        return App = Start();
    }

    public void Dispose()
    {
        App.Dispose();
        Invented.Dispose();
        App.Lists.InUse.Wait();
        foreach (var app in _stopped.Append(App))
        {
            // Waits for a write that is on its way, and lets none come after it: the folder is deleted now.
            app.Texts.Turn(on: false);
            app.Unsure.DeleteAll();
        }

        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }

        File.Delete(TokenFile);
    }

    private PhoneApp Start() => new(Changed(new PhoneEnvironment(Folder, Secrets, Invented.Time, () => _network?.Invoke(Invented.Network) ?? Invented.Network, "1.0") { Invented = First, Moment = () => Moment, Keys = Keys, WhyNotAsk = () => HasScreenLock ? null : NoLock, Os = Android, SystemName = Android.Name, MakeSmaller = (clean, orientation, most) => MakeSmaller(clean, orientation, most) }));

    private PhoneEnvironment Changed(PhoneEnvironment built) => _environment?.Invoke(built) ?? built;
}
