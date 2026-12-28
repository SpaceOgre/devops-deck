using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests;

public sealed class PhoneAppTests
{
    [Test]
    public async Task What_was_connected_is_there_at_the_next_start()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        phone.App.Set(s => s with { Theme = ThemeChoice.Dark });

        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Saved).IsEqualTo(phone.Invented.Connection);
        await Assert.That(next.Settings.Theme).IsEqualTo(ThemeChoice.Dark);
        await Assert.That(next.Session.Lists.Created.Value!).IsNotEmpty();
    }

    /// <summary>The settings, the lists and everything else in the folder: none has the token in any form.</summary>
    [Test]
    public async Task The_token_is_in_no_file()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await phone.App.Session.PullRequest(4821).OpenAsync();
        var (found, read, notRead) = PlainText.Find(phone.Folder, InventedAzureDevOps.Token);
        await Assert.That(read).IsGreaterThan(3);
        await Assert.That(found).IsEmpty();
        await Assert.That(notRead).IsEmpty();
        await Assert.That(phone.HasToken).IsTrue();
        await Assert.That(System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(phone.TokenFile))).DoesNotContain(InventedAzureDevOps.Token);
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain(InventedAzureDevOps.Token);
    }

    [Test]
    [Arguments("a-secret-to-find")]
    [Arguments("a-secret-to-find1")]
    [Arguments("a-secret-to-find12")]
    public async Task The_search_for_a_token_finds_each_form(string secret)
    {
        var folder = Directory.CreateTempSubdirectory("devopsdeck-phone-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "plain"), $"x{secret}x");
            await File.WriteAllTextAsync(Path.Combine(folder, "wide"), $"xy{secret}", System.Text.Encoding.Unicode);
            await File.WriteAllTextAsync(Path.Combine(folder, "header"), "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":" + secret)));
            await File.WriteAllTextAsync(Path.Combine(folder, "other"), "nothing");
            await Assert.That(PlainText.Find(folder, secret).Found.Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["plain", "wide", "header"]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task Disconnecting_removes_everything_and_the_next_start_connects_anew()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        var key = "token " + (InventedApp.Address + "/").ToUpperInvariant();
        await Assert.That(phone.Secrets.Read(key)).IsEqualTo(InventedAzureDevOps.Token);

        phone.App.Navigation.Push(new SettingsScreen());
        phone.App.Disconnect();
        await Assert.That(phone.HasToken).IsFalse();
        await Assert.That(phone.Keys.Names).IsEmpty();
        await Assert.That(phone.App.Session).IsNull();
        await Assert.That(phone.App.Connecting!.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(phone.App.Navigation.Stack.Count).IsEqualTo(1);
        await Assert.That(Directory.EnumerateFiles(phone.Folder, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["settings.json"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(phone.Folder, "settings.json"))).DoesNotContain("fabrikam");

        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Address);
    }

    /// <summary>A list that is being read when the person disconnects must not come back to the phone after it.</summary>
    [Test]
    public async Task A_read_that_was_running_writes_nothing_after_disconnecting()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        var lists = phone.App.Session!.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: false);
        phone.Invented.Pretends = Pretend.Slow;
        var running = lists.RefreshAsync(Place.MyWork, pulled: true);
        phone.App.Disconnect();
        await running;
        await Assert.That(Directory.EnumerateFiles(phone.Folder, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["settings.json"]);
    }

    /// <summary>An answer that comes after it, to a request that could not be taken back, writes nothing either.</summary>
    [Test]
    public async Task An_answer_that_comes_after_disconnecting_writes_nothing()
    {
        var answers = Task.CompletedTask;
        using var phone = new InventedApp(startsConnected: true, network: inner => new WaitingNetwork(inner, _ => answers));
        await phone.App.StartAsync();
        var lists = phone.App.Session!.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: false);
        var late = new TaskCompletionSource();
        answers = late.Task;
        var running = lists.RefreshAsync(Place.MyWork, pulled: true);
        phone.App.Disconnect();
        late.SetResult();
        await running;
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
    }

    [Test]
    public async Task Disconnecting_removes_the_token_before_anything_else()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        (string Key, bool IsAllThere)? first = null;
        phone.Keys.Deleting = name => first ??= (name, phone.App.Session is not null && phone.App.Settings.Connection is not null
            && Directory.Exists(Path.Combine(phone.Folder, "lists")));
        phone.App.Disconnect();
        await Assert.That(first!.Value.Key).StartsWith("devopsdeck-token");
        await Assert.That(first.Value.IsAllThere).IsTrue();
        await Assert.That(phone.App.Connecting!.Reason).IsNull();
    }

    /// <summary>Settings that cannot be written keep neither the token nor the lists, and the screen says it.</summary>
    [Test]
    public async Task Settings_that_cannot_be_emptied_are_said_and_the_rest_goes()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        Directory.CreateDirectory(Path.Combine(phone.Folder, "settings.json.new"));
        phone.App.Disconnect();
        await Assert.That(phone.App.Connecting!.Reason!).StartsWith("The token is removed, but");
        await Assert.That(phone.HasToken).IsFalse();
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
    }

    [Test]
    public async Task A_token_that_cannot_be_removed_is_said_and_the_rest_goes()
    {
        using var phone = new InventedApp(startsConnected: true, secrets: store => new WatchedSecrets(store) { Deleting = () => throw new SecretStoreException("no") });
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        phone.App.Disconnect();
        await Assert.That(phone.App.Connecting!.Reason!).Contains("Revoke it in Azure DevOps");
        await Assert.That(phone.App.Session).IsNull();
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(phone.Folder, "settings.json"))).DoesNotContain("fabrikam");
    }

    /// <summary>A key of Android's Keystore that is gone, as on a phone restored from another.</summary>
    [Test]
    public async Task A_token_that_cannot_be_decrypted_any_more_asks_for_a_new_one()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.Keys.Forget();
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(next.Connecting.Reason).IsEqualTo("Android can no longer decrypt the stored token. Paste a new token: your settings are kept.");
        await next.Connecting.CheckAsync("another-token");
        await next.Connecting.FinishAsync();
        await Assert.That(next.Session!.Saved.TeamId).IsEqualTo(phone.Invented.Connection.TeamId);
    }

    /// <summary>The key is only closed, as on a locked phone: the token is not lost, and coming back to the app is enough.</summary>
    [Test]
    public async Task A_token_that_cannot_be_decrypted_just_now_is_tried_again()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.Keys.AreClosed = true;
        var next = phone.Again();
        await next.StartAsync();
        var asking = next.Connecting!;
        await Assert.That(asking.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(asking.Reason!).Contains("just now").And.Contains("it tries again");
        await next.StartAsync();
        await Assert.That(ReferenceEquals(next.Connecting, asking)).IsTrue();

        phone.Keys.AreClosed = false;
        await next.StartAsync();
        await Assert.That(next.Connecting).IsNull();
        await Assert.That(next.Session).IsNotNull();
        var session = next.Session;
        await next.StartAsync();
        await Assert.That(ReferenceEquals(next.Session, session)).IsTrue();
    }

    /// <summary>It turns out to be gone: then it says so. And a new token given meanwhile is not put aside for the old one.</summary>
    [Test]
    public async Task While_it_waits_for_the_key_the_key_may_be_gone_or_a_new_token_given()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.Keys.AreClosed = true;
        var next = phone.Again();
        await next.StartAsync();
        await next.Connecting!.CheckAsync("another-token");
        phone.Keys.AreClosed = false;
        await next.StartAsync();
        await Assert.That(next.Connecting!.Report).IsNotNull();

        phone.Keys.AreClosed = true;
        next = phone.Again();
        await next.StartAsync();
        phone.Keys.AreClosed = false;
        phone.Keys.Forget();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Reason!).StartsWith("Android can no longer decrypt the stored token.");
    }

    /// <summary>Whoever goes to the browser for a token comes back to the step for it, also when Android stopped the app.</summary>
    [Test]
    public async Task Android_stopping_the_app_keeps_the_address_and_no_token()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        await Assert.That(phone.App.AddressToGoOnWith).IsNull();
        var backs = new List<bool>();
        phone.App.Changed += () => backs.Add(phone.App.CanGoBack);
        phone.App.Connecting!.UseAddress(InventedApp.Address);
        await Assert.That(backs).IsEquivalentTo([true]);
        var address = phone.App.AddressToGoOnWith;
        await Assert.That(address).IsEqualTo(InventedApp.Address);

        var next = phone.Again();
        next.AddressToGoOnWith = address;
        var steps = new List<ConnectStep?>();
        next.Changed += () => steps.Add(next.Connecting?.Step);
        await next.StartAsync();
        await Assert.That(steps.Count).IsEqualTo(1);
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(next.Connecting.Report).IsNull();
    }

    [Test]
    public async Task A_new_token_keeps_the_settings_and_the_place()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.PasteNewToken();
        var flow = phone.App.Connecting!;
        await Assert.That(flow.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(flow.IsNewToken).IsTrue();
        await Assert.That(phone.App.CanGoBack).IsTrue();
        phone.App.Back();
        await Assert.That(phone.App.Connecting).IsNull();
        await Assert.That(phone.App.Session).IsNotNull();

        phone.App.PasteNewToken();
        await phone.App.Connecting!.CheckAsync("another-token");
        await Assert.That(phone.App.Connecting.Report!.Team!.Id).IsEqualTo(phone.Invented.Connection.TeamId);
        await phone.App.Connecting.FinishAsync();
        await Assert.That(phone.App.Session!.Saved.TeamId).IsEqualTo(phone.Invented.Connection.TeamId);
        await Assert.That(phone.Secrets.Read("token " + (InventedApp.Address + "/").ToUpperInvariant())).IsEqualTo("another-token");
    }

    [Test]
    public async Task Another_project_needs_no_new_token_and_comes_beside_the_one_there_is()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.PullRequests, pulled: false);
        phone.App.Projects.Add();
        var flow = phone.App.Connecting!;
        await WaitAsync(() => !flow.IsChecking);
        await Assert.That(flow.Offered.Select(p => p.Id)).DoesNotContain(phone.Invented.Connection.ProjectId);
        await flow.ChooseAsync(flow.Offered[0]);
        await flow.FinishAsync();
        await Assert.That(phone.App.Session!.Saved.Project).IsNotEqualTo(phone.Invented.Connection.Project);
        await Assert.That(phone.App.Session.Lists.Created.Value).IsNull();
        await Assert.That(phone.App.Projects.All.Select(p => p.IsShown)).IsEquivalentTo([false, true]);
    }

    [Test]
    public async Task A_lost_token_asks_for_a_new_one_and_keeps_the_rest()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.Secrets.Delete("token " + (InventedApp.Address + "/").ToUpperInvariant());
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(next.Connecting.Reason!).Contains("Paste a new one");
        await Assert.That(next.CanGoBack).IsFalse();
        await Assert.That(next.Settings.Connection).IsEqualTo(phone.Invented.Connection);
    }

    [Test]
    public async Task Locked_it_connects_to_nothing_until_android_says_who_it_is()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await Assert.That(phone.App.IsLocked).IsFalse();
        phone.App.Left();
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsFalse();
        phone.App.Set(s => s with { AskFingerprint = true });

        phone.App.Navigation.Go(Place.Code);
        phone.App.Left();
        phone.Wait(61);
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
        await Assert.That(phone.App.CanGoBack).IsFalse();
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Place).IsEqualTo(Place.Code);

        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.IsLocked).IsTrue();
        await Assert.That(next.Session).IsNull();
        await next.UnlockAsync();
        await Assert.That(next.IsLocked).IsFalse();
        await Assert.That(next.Session).IsNotNull();
    }

    /// <summary>The way out on a phone whose screen lock was removed: Android has nothing to ask with any more.</summary>
    [Test]
    public async Task Disconnecting_while_locked_opens_the_app_with_nothing_in_it()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Set(s => s with { AskFingerprint = true });

        var next = phone.Again();
        await next.StartAsync();
        next.Disconnect();
        await Assert.That(next.IsLocked).IsFalse();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(next.InventedToken).IsNull();
        await next.StartAsync();
        await Assert.That(next.Session).IsNull();
    }

    [Test]
    public async Task Settings_that_cannot_be_read_stay_locked()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await File.WriteAllTextAsync(Path.Combine(phone.Folder, "settings.json"), "{ \"AskFinger");
        var next = phone.Again();
        await Assert.That(next.IsLocked).IsTrue();
        await next.UnlockAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Address);
    }

    /// <summary>It may be readable again at the next start, so nothing goes, and the screen has the way to remove it all.</summary>
    [Test]
    public async Task Settings_that_cannot_be_read_cost_nothing_and_can_be_removed()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        var file = Path.Combine(phone.Folder, "settings.json");
        var good = await File.ReadAllBytesAsync(file);
        await File.WriteAllBytesAsync(file, good[..^5]);
        var next = phone.Again();
        await next.UnlockAsync();
        await Assert.That(next.Connecting!.Reason!).StartsWith("The app could not read its settings");
        next.Set(s => s with { Theme = ThemeChoice.Dark });
        await Assert.That(phone.HasToken).IsTrue();
        await Assert.That(Directory.GetFiles(Path.Combine(phone.Folder, "lists"), "*", SearchOption.AllDirectories)).IsNotEmpty();
        await Assert.That(await File.ReadAllBytesAsync(file)).IsEquivalentTo(good[..^5]);

        await File.WriteAllBytesAsync(file, good);
        next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Saved).IsEqualTo(phone.Invented.Connection);

        await File.WriteAllBytesAsync(file, good[..^5]);
        next = phone.Again();
        await next.UnlockAsync();
        next.Disconnect();
        await Assert.That(phone.HasToken).IsFalse();
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
        next = phone.Again();
        await Assert.That(next.IsLocked).IsFalse();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Reason).IsNull();
    }

    /// <summary>The first try failed and the one after the lock did not: nobody has to connect again.</summary>
    [Test]
    public async Task Settings_that_can_be_read_a_moment_later_open_the_app()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Set(s => s with { RememberLists = false });
        var file = Path.Combine(phone.Folder, "settings.json");
        var good = await File.ReadAllBytesAsync(file);
        await File.WriteAllBytesAsync(file, []);
        var next = phone.Again();
        await File.WriteAllBytesAsync(file, good);
        await next.UnlockAsync();
        await Assert.That(next.Session!.Saved).IsEqualTo(phone.Invented.Connection);
        await next.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
    }

    /// <summary>The switch of an earlier build turned on less than this one, so it does not count: the person turns this one on. The rest of the file is read.</summary>
    [Test]
    public async Task The_switch_of_an_earlier_build_does_not_turn_on_the_one_of_now()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }) with { RememberLists = false, Theme = ThemeChoice.Dark });
        var file = Path.Combine(phone.Folder, "settings.json");
        var text = await File.ReadAllTextAsync(file);
        await Assert.That(text).Contains("\"ChangePullRequests\"");
        await File.WriteAllTextAsync(file, text.Replace("\"ChangePullRequests\"", "\"VoteAndMerge\"", StringComparison.Ordinal));
        var before = phone.App.Settings;
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That((next.Settings.Theme, next.Settings.RememberLists)).IsEqualTo((ThemeChoice.Dark, false));
        await Assert.That(next.Settings.Shown).IsEqualTo(before.Shown! with { ChangePullRequests = false });
    }

    /// <summary>Connecting after that is for another person perhaps: the lists of before do not stay.</summary>
    [Test]
    public async Task Connecting_after_settings_that_cannot_be_read_forgets_the_lists()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await File.WriteAllTextAsync(Path.Combine(phone.Folder, "settings.json"), "{");
        var next = phone.Again();
        await next.UnlockAsync();
        next.Connecting!.UseAddress(InventedApp.Address + "/Sample%20Project");
        await next.Connecting.CheckAsync("another-token");
        await next.Connecting.FinishAsync();
        await Assert.That(next.Session!.Lists.Created.Value).IsNull();
        next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session).IsNull();
        await Assert.That(next.IsLocked).IsTrue();
    }

    /// <summary>A token without a connection has no screen that removes it, so the start does.</summary>
    [Test]
    public async Task Settings_without_a_connection_leave_no_token_and_no_lists()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await File.WriteAllTextAsync(Path.Combine(phone.Folder, "settings.json"), "{ \"Theme\": \"Dark\" }");
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(next.Connecting.Reason).IsNull();
        await Assert.That(next.Settings.Theme).IsEqualTo(ThemeChoice.Dark);
        await Assert.That(phone.HasToken).IsFalse();
        await Assert.That(FilesOf(phone)).IsEquivalentTo(["settings.json"]);
    }

    /// <summary>The phone stopped after the token was stored and before the connection was: the next start removes it.</summary>
    [Test]
    public async Task A_token_that_was_stored_without_its_connection_goes_at_the_next_start()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var flow = phone.App.Connecting!;
        flow.UseAddress(InventedApp.Address + "/Sample%20Project");
        await flow.CheckAsync("an-invented-token");
        phone.Keys.Made = () => Directory.CreateDirectory(Path.Combine(phone.Folder, "settings.json.new"));
        await flow.FinishAsync();
        await Assert.That(phone.HasToken).IsTrue();

        Directory.Delete(Path.Combine(phone.Folder, "settings.json.new"));
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Connecting!.Step).IsEqualTo(ConnectStep.Address);
        await Assert.That(phone.HasToken).IsFalse();
    }

    /// <summary>The app goes on with the token it had, also after another start.</summary>
    [Test]
    public async Task A_new_token_that_cannot_be_stored_keeps_the_one_before()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.PasteNewToken();
        await phone.App.Connecting!.CheckAsync("another-token");
        phone.Keys.Made = () => throw new TokenKeyException("no");
        await phone.App.Connecting.FinishAsync();
        await Assert.That(phone.App.Connecting!.Trouble!.Text).IsEqualTo("Android could not store the token.");

        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Saved).IsEqualTo(phone.Invented.Connection);
        await Assert.That(next.InventedToken).IsEqualTo(InventedAzureDevOps.Token);
    }

    /// <summary>The store has room for one token: that of the organisation before must not take the new one with it.</summary>
    [Test]
    public async Task Another_organisation_keeps_its_new_token()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.SaveAsync(phone.Invented.Connection with { Organisation = "https://dev.azure.com/contoso-sample" }, "another-token");
        await Assert.That(phone.App.InventedToken).IsEqualTo("another-token");
        await Assert.That(phone.Keys.Names.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Screenshots_are_blocked_while_a_token_is_asked_for_and_as_chosen()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await Assert.That(phone.App.BlocksScreenshots).IsFalse();
        phone.App.PasteNewToken();
        await Assert.That(phone.App.BlocksScreenshots).IsTrue();
        phone.App.Back();
        await Assert.That(phone.App.BlocksScreenshots).IsFalse();
        phone.App.Set(s => s with { HideContent = true });
        await Assert.That(phone.App.BlocksScreenshots).IsTrue();
    }

    [Test]
    public async Task Turning_the_lists_off_removes_them()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(Directory.GetFiles(Path.Combine(phone.Folder, "lists"), "*", SearchOption.AllDirectories)).IsNotEmpty();
        phone.App.Set(s => s with { RememberLists = false });
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "lists"))).IsFalse();
        await phone.App.Session.Lists.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(Directory.Exists(Path.Combine(phone.Folder, "lists"))).IsFalse();
    }

    private static IEnumerable<string> FilesOf(InventedApp phone) =>
        Directory.EnumerateFiles(phone.Folder, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!);

    private sealed class WatchedSecrets(ISecretStore store) : ISecretStore
    {
        public Action? Deleting { get; set; }

        public string Description => store.Description;

        public string? Read(string key) => store.Read(key);

        public void Write(string key, string secret) => store.Write(key, secret);

        public bool Delete(string key)
        {
            Deleting?.Invoke();
            return store.Delete(key);
        }
    }

    private static async Task WaitAsync(Func<bool> until)
    {
        for (var i = 0; i < 500 && !until(); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(until()).IsTrue();
    }
}
