using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Storage;

public sealed class TokenStoreTests : IDisposable
{
    private const string Here = "token HTTPS://DEV.AZURE.COM/FABRIKAM-SAMPLE/";
    private const string Elsewhere = "token HTTPS://DEV.AZURE.COM/CONTOSO-SAMPLE/";
    private const string First = "the-first-invented-token";
    private const string Second = "the-second-invented-token";

    private readonly string _folder = Directory.CreateTempSubdirectory("devopsdeck-phone-").FullName;
    private readonly InventedKeys _keys = new();

    private string Token => Path.Combine(_folder, "token");

    private string Half => Token + ".new";

    [Test]
    public async Task It_is_read_only_for_what_it_was_stored_for_and_is_in_no_file_as_it_is()
    {
        var store = Store();
        await Assert.That(store.Read(Here)).IsNull();
        store.Write(Here, First);
        await Assert.That(Store().Read(Here)).IsEqualTo(First);
        await Assert.That(() => store.Read(Elsewhere)).Throws<SecretStoreException>();
        await Assert.That(PlainText.Find(_folder, First).Found).IsEmpty();
        await Assert.That(PlainText.Find(_folder, First).Read).IsEqualTo(1);
    }

    /// <summary>There is room for one, also for another organisation; and each time only the new key stays.</summary>
    [Test]
    public async Task A_new_one_takes_the_place_of_the_one_before()
    {
        var store = Store();
        foreach (var (key, secret) in new[] { (Here, First), (Here, Second), (Elsewhere, First), (Here, Second) })
        {
            store.Write(key, secret);
            await Assert.That(store.Read(key)).IsEqualTo(secret);
            await Assert.That(_keys.Names.Count).IsEqualTo(1);
            await Assert.That(Directory.GetFiles(_folder)).IsEquivalentTo([Token]);
        }

        await Assert.That(() => store.Read(Elsewhere)).Throws<SecretStoreException>();
    }

    /// <summary>The key could not be used, or its file not be written: the phone goes on with the token it had.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_replacement_that_fails_keeps_the_one_before(bool isTheFile)
    {
        var store = Store();
        store.Write(Here, First);
        if (isTheFile)
        {
            Directory.CreateDirectory(Half);
        }
        else
        {
            _keys.Made = () => throw new TokenKeyException("no");
        }

        var refused = await Assert.That(() => store.Write(Here, Second)).Throws<SecretStoreException>();
        await Assert.That(refused!.Message).IsEqualTo("Android could not store the token.");
        await Assert.That(Store().Read(Here)).IsEqualTo(First);

        _keys.Made = null;
        if (isTheFile)
        {
            Directory.Delete(Half);
        }

        store.Write(Here, Second);
        await Assert.That(store.Read(Here)).IsEqualTo(Second);
        await Assert.That(_keys.Names.Count).IsEqualTo(1);
    }

    /// <summary>The key goes first: from then on the file is noise.</summary>
    [Test]
    public async Task Deleting_starts_with_the_keys_and_leaves_nothing()
    {
        var store = Store();
        store.Write(Here, First);
        await File.WriteAllTextAsync(Half, "cut off");
        List<bool> filesThere = [];
        _keys.Deleting = _ => filesThere.Add(File.Exists(Token) && File.Exists(Half));
        await Assert.That(store.Delete(Here)).IsTrue();
        await Assert.That(filesThere).IsEquivalentTo([true, true]);
        await Assert.That(_keys.Names).IsEmpty();
        await Assert.That(Directory.EnumerateFileSystemEntries(_folder)).IsEmpty();
        await Assert.That(store.Delete(Here)).IsFalse();
    }

    /// <summary>Whichever step fails, the others are done, and the token cannot be read any more.</summary>
    [Test]
    [Arguments("devopsdeck-token-a")]
    [Arguments("devopsdeck-token-b")]
    [Arguments("token")]
    [Arguments("token.new")]
    public async Task Deleting_goes_on_after_a_step_that_fails(string step)
    {
        var store = Store();
        store.Write(Here, First);
        store.Write(Here, Second);
        await File.WriteAllTextAsync(Half, "cut off");
        var stored = await File.ReadAllBytesAsync(Token);
        List<string> keys = [];
        _keys.Deleting = name =>
        {
            keys.Add(name);
            if (name == step)
            {
                throw new TokenKeyException("no");
            }
        };
        if (step.StartsWith("token", StringComparison.Ordinal))
        {
            // A folder in the place of a file cannot be deleted as one.
            File.Delete(Path.Combine(_folder, step));
            Directory.CreateDirectory(Path.Combine(_folder, step));
        }

        store.Delete(Here);
        await Assert.That(keys).IsEquivalentTo(["devopsdeck-token-a", "devopsdeck-token-b"]);
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
        if (step == "token")
        {
            // As if the file had stayed.
            Directory.Delete(Token);
            await File.WriteAllBytesAsync(Token, stored);
            await Assert.That(() => store.Read(Here)).Throws<SecretStoreException>();
        }
        else
        {
            await Assert.That(store.Read(Here)).IsNull();
        }
    }

    [Test]
    public async Task Deleting_that_leaves_a_key_and_its_file_is_said()
    {
        var store = Store();
        store.Write(Here, First);
        _keys.Deleting = _ => throw new TokenKeyException("no");
        Directory.CreateDirectory(Half);
        var refused = await Assert.That(() => store.Delete(Here)).Throws<SecretStoreException>();
        await Assert.That(refused!.Message).IsEqualTo("Android could not remove the token.");
    }

    [Test]
    [Arguments(new byte[] { 9, 12, 1, 2, 3 })]
    [Arguments(new byte[] { 0, 200, 1, 2, 3 })]
    [Arguments(new byte[] { 0, 2, 1, 2, 3 })]
    public async Task A_file_that_is_not_one_of_its_own_is_said(byte[] content)
    {
        var store = Store();
        store.Write(Here, First);
        await File.WriteAllBytesAsync(Token, content);
        var refused = await Assert.That(() => store.Read(Here)).Throws<SecretStoreException>();
        await Assert.That(refused!.Message).IsEqualTo("Android can no longer decrypt the stored token.");
    }

    [Test]
    public async Task A_key_that_is_gone_is_said_and_a_new_token_works()
    {
        var store = Store();
        store.Write(Here, First);
        _keys.Forget();
        await Assert.That(() => store.Read(Here)).Throws<SecretStoreException>();
        store.Write(Here, Second);
        await Assert.That(store.Read(Here)).IsEqualTo(Second);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private TokenStore Store() => new(Token, _keys);
}
