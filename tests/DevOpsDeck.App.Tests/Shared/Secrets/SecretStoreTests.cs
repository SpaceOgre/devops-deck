using DevOpsDeck.App.Shared.Secrets;

namespace DevOpsDeck.App.Tests.Shared.Secrets;

public class SecretStoreTests
{
    [Test]
    public async Task In_memory_store_reads_writes_and_deletes()
    {
        await RoundTrip(new InMemorySecretStore(), "unit");
    }

    /// <summary>
    /// Runs against the real Windows Credential Manager with a throwaway key, and deletes it again. The macOS
    /// Keychain store has the same contract but can only run on a Mac.
    /// </summary>
    [Test]
    public async Task Windows_credential_manager_reads_writes_and_deletes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new WindowsCredentialStore();
        var key = $"test/{Guid.NewGuid():N}";
        try
        {
            await RoundTrip(store, key);
        }
        finally
        {
            store.Delete(key);
        }

        await Assert.That(store.Read(key)).IsNull();
    }

    private static async Task RoundTrip(ISecretStore store, string key)
    {
        await Assert.That(store.Read(key)).IsNull();
        await Assert.That(store.Delete(key)).IsFalse();

        store.Write(key, "first-secret-åäö");
        await Assert.That(store.Read(key)).IsEqualTo("first-secret-åäö");

        store.Write(key, "second-secret");
        await Assert.That(store.Read(key)).IsEqualTo("second-secret");

        await Assert.That(store.Delete(key)).IsTrue();
        await Assert.That(store.Read(key)).IsNull();
    }
}
