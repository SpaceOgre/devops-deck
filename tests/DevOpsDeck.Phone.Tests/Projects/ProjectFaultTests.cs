using System.Text;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Projects;

/// <summary>The projects when the phone is full, or Android stops the app in the middle: never one project's things under another's name.</summary>
public sealed class ProjectFaultTests
{
    private static readonly string _good = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    // ---- A file is chosen, and Android stops the app under its list of files ----

    /// <summary>Not known any more for which of several projects: nothing is replaced, and the app says so.</summary>
    [Test]
    [Arguments("")]
    [Arguments("Sample Project")]
    [Arguments(TwoProjects.Twins)]
    public async Task A_file_for_nobody_knows_which_project_is_refused(string named)
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("first.json", Bytes(_good));
        await both.Phone.Again().StartAsync();
        both.App.Profiles.Choose("second.json", Bytes(Named(named, "Another team")));
        await Assert.That((both.App.Profiles.Of(TwoProjects.Sample)!.Name, both.App.Profiles.Of(TwoProjects.Twin))).IsEqualTo(("Fabrikam sample team", null));
        await Assert.That(both.App.TakeWords()).Contains("was not used");
    }

    /// <summary>Android keeps for which one it was, and the file goes there.</summary>
    [Test]
    public async Task A_file_goes_to_the_project_it_was_chosen_for_after_a_stop()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Twin;
        var kept = both.App.Profiles.ChoosingFor;
        var app = both.Phone.Again();
        app.Profiles.ChoosingFor = kept;
        app.Profiles.Choose("second.json", Bytes(Named(string.Empty, "Another team").Replace("Sample Project Team", "Twin Project Team", StringComparison.Ordinal)));
        await app.StartAsync();
        await Assert.That((app.Profiles.Of(TwoProjects.Sample), app.Profiles.Of(TwoProjects.Twin)?.Name)).IsEqualTo((null, "Another team"));
        await Assert.That(app.Profiles.ChoosingFor).IsNull();
    }

    /// <summary>Android's part of it: what is given to its saved state is taken from there.</summary>
    [Test]
    public async Task Android_keeps_which_project_a_file_is_chosen_for()
    {
        var activity = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "android", "MainActivity.cs"));
        await Assert.That(activity).Contains("PutString(ProfileKey, Host.App.Profiles.ChoosingFor").And.Contains("GetString(ProfileKey)");
    }

    // ---- A profile of before the update, for a project the phone does not have ----

    /// <summary>It is shown with its project, is used when that is added, and can be removed.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task An_old_profile_of_an_absent_project_is_seen(bool isAdded)
    {
        using var both = await TwoProjects.OpenAsync();
        await OldProfileAsync(both, Named("Platform", "The platform team"));
        await both.Phone.Again().StartAsync();
        await Assert.That(both.App.Profiles.Waiting).IsEqualTo(new Phone.Team.WaitingProfile("The platform team", "Platform"));
        var platform = Guid.NewGuid();
        if (isAdded)
        {
            await both.App.SaveAsync(both.Phone.Invented.Connection with { Project = "Platform", ProjectId = platform }, InventedAzureDevOps.Token);
        }
        else
        {
            both.App.Profiles.RemoveWaiting();
        }

        await Assert.That((both.App.Profiles.Waiting, both.App.Profiles.Of(platform)?.Name)).IsEqualTo((null, isAdded ? "The platform team" : null));
        await Assert.That(File.Exists(Path.Combine(both.Phone.Folder, "team-profile.json"))).IsFalse();
    }

    // ---- The phone is full ----

    /// <summary>The choice cannot be kept: the project on screen stays, with everything that says which it is, and the person is told.</summary>
    [Test]
    public async Task A_switch_that_cannot_be_kept_changes_nothing()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Navigation.Push(new WorkItemScreen(4101));
        var (session, screens) = (both.Session, both.App.SaveScreens());
        using (Full(both, "settings.json.new"))
        {
            await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
            await Assert.That(both.App.Projects.Problem).IsEqualTo("The phone could not keep which project is shown, so it stays. Its storage may be full.");
            await Assert.That((both.Session == session, both.App.Projects.Shown!.Id, both.App.Settings.ShownProject)).IsEqualTo((true, TwoProjects.Sample, TwoProjects.Sample));
            await Assert.That(both.App.SaveScreens()).IsEqualTo(screens);
        }

        await both.ToAsync(TwoProjects.Twin);
    }

    /// <summary>Nor can the removal: the project is there with all it has.</summary>
    [Test]
    public async Task A_removal_that_cannot_be_kept_removes_nothing()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("first.json", Bytes(_good));
        await both.ToAsync(TwoProjects.Twin);
        using (Full(both, "settings.json.new"))
        {
            await Assert.That(await both.App.Projects.RemoveAsync(TwoProjects.Sample)).IsFalse();
            await Assert.That(both.App.Projects.Problem).IsNotNull();
        }

        await Assert.That((both.App.Settings.Projects.Count, both.App.Profiles.Of(TwoProjects.Sample)!.Name)).IsEqualTo((2, "Fabrikam sample team"));
    }

    /// <summary>Nor another project that is added: the one on screen stays, and is still the one that is stored.</summary>
    [Test]
    public async Task Adding_that_cannot_be_kept_changes_nothing()
    {
        using var both = await TwoProjects.OpenAsync();
        var session = both.Session;
        using (Full(both, "settings.json.new"))
        {
            await Assert.That(async () => await both.App.SaveAsync(both.Phone.Invented.Connection with { Project = "Platform", ProjectId = Guid.NewGuid() }, InventedAzureDevOps.Token)).ThrowsException();
        }

        await Assert.That((both.Session == session, both.App.Settings.Projects.Count, both.App.Settings.ShownProject)).IsEqualTo((true, 2, TwoProjects.Sample));
    }

    /// <summary>The profile of a version with one project cannot be moved: it is used from where it is, and removed there.</summary>
    [Test]
    public async Task An_old_profile_that_cannot_be_moved_is_used()
    {
        using var both = await TwoProjects.OpenAsync();
        await OldProfileAsync(both, _good);
        using (Full(both, "profiles", isFile: true))
        {
            await both.Phone.Again().StartAsync();
            await Assert.That(both.App.Profiles.Of(TwoProjects.Sample)?.Name).IsEqualTo("Fabrikam sample team");
            await Assert.That(both.Session.Team).IsNotNull();
            both.App.Profiles.Remove(TwoProjects.Sample);
        }

        await both.Phone.Again().StartAsync();
        await Assert.That(both.App.Profiles.Of(TwoProjects.Sample)).IsNull();
    }

    // ---- Android stopped the app while a project was removed ----

    /// <summary>What was left of it goes at the next start, and does not come back with the project. What was written is kept on purpose.</summary>
    [Test]
    public async Task What_was_left_of_a_removed_project_does_not_come_back()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("first.json", Bytes(_good));
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        var page = both.Session.Comment(new(CommentOn.WorkItem, 4101));
        await page.OpenAsync();
        page.Write("begun");
        await both.App.Lists.InUse;
        await both.ToAsync(TwoProjects.Twin);

        // The settings are written, and nothing is deleted yet.
        both.App.Set(s => s with { Projects = [.. s.Projects.Where(p => p.Connection.ProjectId != TwoProjects.Sample)] });
        var (lists, profile) = (Path.Combine(both.Phone.Folder, "lists", $"{TwoProjects.Sample:N}"), Path.Combine(both.Phone.Folder, "profiles", $"{TwoProjects.Sample:N}.json"));
        await Assert.That((Directory.Exists(lists), File.Exists(profile))).IsEqualTo((true, true));
        await both.Phone.Again().StartAsync();
        await Assert.That((Directory.Exists(lists), File.Exists(profile))).IsEqualTo((false, false));
        await both.App.SaveAsync(both.Phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That((both.App.Profiles.Of(TwoProjects.Sample), both.Session.Lists.Created.Value)).IsEqualTo((null, null));
        await Assert.That(both.Session.Comment(new(CommentOn.WorkItem, 4101)).Text).IsEqualTo("begun");
    }

    /// <summary>Nor is anything said of a write in it.</summary>
    [Test]
    public async Task Nothing_is_said_of_a_project_that_is_gone()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Set(s => s with { LetGo = [new LetGoWrite(TwoProjects.Twin, "of the twin"), new LetGoWrite(TwoProjects.Sample, "of the first")] });
        await Assert.That(await both.App.Projects.RemoveAsync(TwoProjects.Twin)).IsTrue();
        await Assert.That(both.App.Settings.LetGo.Select(l => l.Words)).IsEquivalentTo(["of the first"]);
    }

    private static Task OldProfileAsync(TwoProjects both, string text)
    {
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("team.json", Bytes(_good));
        var file = Path.Combine(both.Phone.Folder, "profiles", $"{TwoProjects.Sample:N}.json");
        var kept = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        kept["Text"] = text;
        File.Delete(file);
        return File.WriteAllTextAsync(Path.Combine(both.Phone.Folder, "team-profile.json"), kept.ToJsonString());
    }

    // Nothing can be written under this name: a folder, or a file, has it.
    private static Blocked Full(TwoProjects both, string name, bool isFile = false) => new(Path.Combine(both.Phone.Folder, name), isFile);

    private static string Named(string project, string name)
    {
        var profile = System.Text.Json.Nodes.JsonNode.Parse(_good, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        profile["name"] = name;
        _ = project.Length == 0 ? profile.Remove("project") : (profile["project"] = project) is not null;
        return profile.ToJsonString();
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private sealed class Blocked : IDisposable
    {
        private readonly string _path;
        private readonly bool _isFile;

        internal Blocked(string path, bool isFile)
        {
            (_path, _isFile) = (path, isFile);
            if (isFile)
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }

                File.WriteAllText(path, string.Empty);
            }
            else
            {
                Directory.CreateDirectory(path);
            }
        }

        public void Dispose()
        {
            if (_isFile)
            {
                File.Delete(_path);
            }
            else
            {
                Directory.Delete(_path);
            }
        }
    }
}
