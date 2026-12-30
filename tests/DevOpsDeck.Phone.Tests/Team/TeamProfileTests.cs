using System.Text;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Team;

/// <summary>A team profile from a file: what is taken, what is refused and in which words, and when it is gone.</summary>
public sealed class TeamProfileTests
{
    private static readonly string _good = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    [Test]
    public async Task A_good_file_is_used_at_once_and_after_a_restart()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        await Assert.That((app.Profiles.Of(app.Settings.Connection!.ProjectId), app.Session!.Team)).IsEqualTo((null, null));
        app.Profiles.Choose("web.profile.json", Bytes(_good));
        await Assert.That(app.Profiles.RefusalOf(app.Settings.Connection!.ProjectId)).IsNull();
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Name).IsEqualTo("Fabrikam sample team");
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Has).IsEqualTo("3 environments, 9 deploy targets.");
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.From(invented.Invented.Time)).IsEqualTo($"From web.profile.json, {Trouble.Clock(invented.Invented.Time.GetUtcNow(), invented.Invented.Time)}");
        await Assert.That(app.Session!.Team!.Tabs.Count).IsEqualTo(3);

        // It is a file on the phone only.
        await Assert.That(invented.Invented.Requests.Any(r => r.Contains("profile", StringComparison.OrdinalIgnoreCase))).IsFalse();

        app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Name).IsEqualTo("Fabrikam sample team");
        await Assert.That(app.Session!.Team!.Tabs.Count).IsEqualTo(3);

        app.Profiles.Remove(app.Settings.Connection!.ProjectId);
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)).IsNull();
        await Assert.That(app.Session.Team).IsNull();
        app = invented.Again();
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)).IsNull();
        await Assert.That(WatchedPhone.TextIn(invented.Folder)).DoesNotContain("orders-api docs");
    }

    /// <summary>The targets of one profile say nothing about what was read for another.</summary>
    [Test]
    public async Task What_was_read_for_the_profile_before_is_not_shown_for_this_one()
    {
        using var invented = await StartedAsync();
        invented.App.Profiles.Choose("one.json", Bytes(_good));
        await invented.App.Session!.Team!.Releases!.OpenAsync();
        var app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.Session!.Team!.Deployments!.Apps).IsNotEmpty();

        app.Profiles.Choose("two.json", Bytes(_good.Replace("Fabrikam sample team", "Another", StringComparison.Ordinal)));
        app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.Session!.Team!.Deployments!.Apps).IsEmpty();
        await Assert.That(app.Session.Team.Releases!.Groups).IsNull();
    }

    [Test]
    public async Task What_is_refused_changes_nothing_and_says_why()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        app.Profiles.Choose("good.json", Bytes(_good));
        (string Text, string Words)[] wrong =
        [
            ("", "x.json is not valid JSON"),
            ("null", "x.json is empty"),
            ("[]", "x.json"),
            ("%PDF-1.4", "x.json is not valid JSON (line 1)."),
            ("{\n  \"organizationUrl\": 7\n}", "x.json, line 2: \"organizationUrl\" has a value of the wrong type."),
            (new string('[', 5000), "x.json is not valid JSON"),
            ("{}", "organizationUrl"),
            ("{\"organizationUrl\":\"https://dev.azure.com/fabrikam-sample\",\"environments\":[null]}", "x.json"),
            ("{\"organizationUrl\":\"https://dev.azure.com/fabrikam-sample\",\"deployments\":{\"targets\":[null]}}", "x.json"),
            (_good.Replace("\"environment\": \"Demo\"", "\"environment\": \"Deno\"", StringComparison.Ordinal), "line "),
            (_good.Replace("com/fabrikam-sample", "com/contoso-test", StringComparison.Ordinal), "This profile is for the organisation contoso-test, and the phone is connected to fabrikam-sample."),
            (_good.Replace("\"Sample Project\"", "\"Billing\"", StringComparison.Ordinal), "This profile is for the project Billing, and the phone is connected to Sample Project."),
            (_good.Replace("\"Sample Project Team\"", "\"Ledger\"", StringComparison.Ordinal), "This profile is for the team Ledger, and the phone is connected to Sample Project Team."),
            (_good.Replace("Fabrikam sample team", InventedAzureDevOps.Token, StringComparison.Ordinal), "x.json has your token in it."),
            (_good + new string(' ', TeamProfile.MaxBytes), TeamProfile.TooLarge),
        ];
        foreach (var (text, words) in wrong)
        {
            app.Profiles.Choose("x.json", Bytes(text));
            await Assert.That(app.Profiles.RefusalOf(app.Settings.Connection!.ProjectId)).Contains(words).Because(text.Length > 200 ? words : text);
            await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Name).IsEqualTo("Fabrikam sample team");
        }

        app.Profiles.Choose(null, null);
        await Assert.That(app.Profiles.RefusalOf(app.Settings.Connection!.ProjectId)).IsEqualTo(TeamProfile.NotReadable(InventedApp.Android));
        app.Profiles.Choose("good.json", Bytes(_good));
        await Assert.That(app.Profiles.RefusalOf(app.Settings.Connection!.ProjectId)).IsNull();
    }

    /// <summary>Any file can be chosen: whatever is in it, the app says something and goes on.</summary>
    [Test]
    public async Task A_broken_file_never_stops_the_app()
    {
        using var invented = await StartedAsync();
        var random = new Random(4711);
        var refused = 0;
        for (var i = 0; i < 400; i++)
        {
            var bytes = Bytes(_good);
            foreach (var _ in Enumerable.Range(0, random.Next(1, 6)))
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            invented.App.Profiles.Choose("x.json", i % 4 == 0 ? bytes[..random.Next(bytes.Length)] : bytes);
            refused += invented.App.Profiles.RefusalOf(invented.App.Settings.Connection!.ProjectId) is null ? 0 : 1;
            await Assert.That(invented.App.Profiles.RefusalOf(invented.App.Settings.Connection!.ProjectId) is null || invented.App.Profiles.RefusalOf(invented.App.Settings.Connection!.ProjectId)!.Length > 5).IsTrue();
        }

        await Assert.That(refused).IsGreaterThan(100);
    }

    [Test]
    public async Task A_kept_file_that_is_damaged_is_no_profile()
    {
        using var invented = await StartedAsync();
        invented.App.Profiles.Choose("good.json", Bytes(_good));
        await File.WriteAllTextAsync(Path.Combine(invented.Folder, "profiles", $"{invented.Invented.Connection.ProjectId:N}.json"), "{\"FileName\":");
        var app = invented.Again();
        await app.StartAsync();
        await Assert.That((app.Profiles.Of(app.Settings.Connection!.ProjectId), app.Session!.Team)).IsEqualTo((null, null));
    }

    [Test]
    public async Task Disconnecting_removes_it()
    {
        using var invented = await StartedAsync();
        invented.App.Profiles.Choose("good.json", Bytes(_good));
        await Assert.That(WatchedPhone.TextIn(invented.Folder)).Contains("Fabrikam sample team");
        invented.App.Disconnect();
        await Assert.That(invented.App.Profiles.Of(invented.Invented.Connection.ProjectId)).IsNull();
        await Assert.That(WatchedPhone.TextIn(invented.Folder)).DoesNotContain("Fabrikam");
        await Assert.That(Directory.Exists(Path.Combine(invented.Folder, "profiles"))).IsFalse();
    }

    [Test]
    public async Task For_another_project_it_is_kept_and_not_used()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        app.Profiles.Choose("good.json", Bytes(_good));
        await app.SaveAsync(app.Settings.Connection! with { Project = "Billing" }, InventedAzureDevOps.Token);
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Problem).IsEqualTo("This profile is for the project Sample Project, and the phone is connected to Billing.");
        await Assert.That((app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Used, app.Profiles.Of(app.Settings.Connection!.ProjectId)!.Has, app.Session!.Team)).IsEqualTo((null, null, null));
        await app.SaveAsync(app.Settings.Connection! with { Project = "Sample Project" }, InventedAzureDevOps.Token);
        await Assert.That(app.Session!.Team!.Tabs.Count).IsEqualTo(3);
    }

    [Test]
    public async Task A_file_chosen_while_it_is_locked_waits()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        await app.TurnLockOnAsync(() => Task.FromResult(true));
        app.Left();
        invented.Wait(600);
        app.Profiles.Choose("good.json", Bytes(_good));
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)).IsNull();
        app.Returned();
        await Assert.That((app.IsLocked, app.Profiles.Of(app.Settings.Connection!.ProjectId))).IsEqualTo((true, null));
        await app.UnlockAsync();
        await Assert.That(app.Profiles.Of(app.Settings.Connection!.ProjectId)).IsNotNull();
        await Assert.That(app.Session!.Team).IsNotNull();
    }

    [Test]
    [Arguments(null, "The file")]
    [Arguments("a\nb\u202e.json", "ab.json")]
    public async Task A_file_name_is_one_plain_line(string? name, string shown) => await Assert.That(TeamProfile.Plain(name)).IsEqualTo(shown);

    [Test]
    public async Task A_profile_with_less_says_which_tab_is_not_there()
    {
        using var invented = await StartedAsync();
        invented.App.Profiles.Choose("less.json", Bytes("{\"organizationUrl\":\"https://fabrikam-sample.visualstudio.com\"}"));
        await Assert.That((invented.App.Profiles.RefusalOf(invented.App.Settings.Connection!.ProjectId), invented.App.Profiles.Of(invented.App.Settings.Connection!.ProjectId)!.Name, invented.App.Session!.Team)).IsEqualTo((null, "less.json", null));
        await Assert.That(invented.App.Profiles.Of(invented.App.Settings.Connection!.ProjectId)!.Has).IsEqualTo(
            "0 environments, 0 deploy targets. Without deploy targets there is no Deployments tab. It does not say how versions are tagged, so there is no Releases tab.");
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static async Task<InventedApp> StartedAsync()
    {
        var app = new InventedApp(startsConnected: true);
        await app.App.StartAsync();
        return app;
    }
}
