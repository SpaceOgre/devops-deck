using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests;

public sealed class NavigationTests
{
    [Test]
    public async Task Back_closes_what_was_opened_then_goes_to_mine_then_out()
    {
        var navigation = new Navigation();
        navigation.Go(Place.PullRequests);
        navigation.Push(new PullRequestScreen(4821));
        navigation.Push(new FileScreen(4821, "/src/a.cs"));

        await Assert.That(navigation.Back()).IsTrue();
        await Assert.That(navigation.Top).IsEqualTo(new PullRequestScreen(4821));
        await Assert.That(navigation.Back()).IsTrue();
        await Assert.That(navigation.Top).IsEqualTo(new PlaceScreen(Place.PullRequests));
        await Assert.That(navigation.Back()).IsTrue();
        await Assert.That(navigation.Top).IsEqualTo(new PlaceScreen(Place.MyWork));
        await Assert.That(navigation.CanGoBack).IsFalse();
        await Assert.That(navigation.Back()).IsFalse();
    }

    [Test]
    public async Task Another_place_starts_a_new_stack()
    {
        var navigation = new Navigation();
        navigation.Push(new PullRequestScreen(4821));
        navigation.Go(Place.Code);
        await Assert.That(navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.Code) });
    }

    /// <summary>Settings opens from every place, and back from it is that place.</summary>
    [Test]
    [Arguments(Place.MyWork, "My work")]
    [Arguments(Place.Sprints, "Sprints")]
    [Arguments(Place.PullRequests, "Pull requests")]
    [Arguments(Place.Pipelines, "Pipelines")]
    [Arguments(Place.Code, "Code")]
    public async Task Settings_goes_back_to_the_place_it_was_opened_from(Place place, string name)
    {
        var navigation = new Navigation();
        navigation.Go(place);
        navigation.Push(new SettingsScreen());
        await Assert.That(navigation.Back()).IsTrue();
        await Assert.That(navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(place) });
        await Assert.That(Navigation.NameOf(place)).IsEqualTo(name);
    }

    /// <summary>A diagram's text is what was read, or what somebody is writing: after a restart the page it is on is shown.</summary>
    [Test]
    public async Task A_diagram_opened_large_is_never_saved()
    {
        var navigation = new Navigation();
        navigation.Push(new WorkItemScreen(4102));
        navigation.Push(new DiagramScreen("graph TD\n Secret --> Plan", new Uri("https://dev.azure.com/sample/page")));
        var saved = navigation.Save();
        await Assert.That(saved).DoesNotContain("Secret").And.DoesNotContain("sample/page");

        var restored = new Navigation();
        restored.Restore(saved);
        await Assert.That(restored.Top).IsEqualTo(new WorkItemScreen(4102));
    }

    [Test]
    public async Task A_tab_is_not_a_step_back()
    {
        var navigation = new Navigation();
        navigation.Push(new PullRequestScreen(4821));
        navigation.Replace(new PullRequestScreen(4821, PullRequestTab.Files));
        navigation.Back();
        await Assert.That(navigation.Top).IsEqualTo(new PlaceScreen(Place.MyWork));
    }

    /// <summary>From one page to the next and back again is the way the person went, however often they came by a page.</summary>
    [Test]
    public async Task Back_goes_the_way_through_the_wiki_s_links()
    {
        var wiki = Guid.NewGuid();
        var (one, two) = (new WikiPageScreen(wiki, "main", "/One"), new WikiPageScreen(wiki, "main", "/Two", "below"));
        var navigation = new Navigation();
        navigation.Go(Place.Code);
        navigation.Push(one);
        navigation.Push(two);
        navigation.Push(one);
        foreach (var expected in new Screen[] { two, one, new PlaceScreen(Place.Code) })
        {
            navigation.Back();
            await Assert.That(navigation.Top).IsEqualTo(expected);
        }
    }

    [Test]
    public async Task A_link_to_the_page_that_is_open_moves_in_it()
    {
        var wiki = Guid.NewGuid();
        var page = new WikiPageScreen(wiki, "main", "/One");
        var navigation = new Navigation();
        navigation.Go(Place.Code);
        navigation.Push(page);
        navigation.Arrive(page with { Anchor = "below" }, startsApp: false);
        await Assert.That(navigation.Stack.Count).IsEqualTo(2);
        await Assert.That(navigation.Top).IsEqualTo(page with { Anchor = "below" });
        navigation.Arrive(page, startsApp: false);
        await Assert.That(navigation.Stack.Count).IsEqualTo(2);
        navigation.Arrive(page with { Path = "/Two" }, startsApp: false);
        await Assert.That(navigation.Stack.Count).IsEqualTo(3);
    }

    [Test]
    public async Task A_wiki_link_gives_way_to_its_page_and_is_never_saved()
    {
        var page = new WikiPageScreen(Guid.NewGuid(), "main", "/One");
        var navigation = new Navigation();
        navigation.Arrive(new WikiLinkScreen("Guide", null, 12, null, null), startsApp: true);
        await Assert.That(navigation.Save()).DoesNotContain("Guide");
        navigation.Found(page);
        await Assert.That(navigation.Top).IsEqualTo(page);
        await Assert.That(navigation.CanGoBack).IsFalse();

        var restored = new Navigation();
        restored.Restore(navigation.Save());
        await Assert.That(restored.Top).IsEqualTo(page);
    }

    [Test]
    public async Task Another_branch_is_of_the_folders_above_too()
    {
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        var navigation = new Navigation();
        navigation.Go(Place.Code);
        navigation.Push(new CodeFolderScreen(two, "main", "/"));
        navigation.Push(new CodeFolderScreen(one, "main", "/"));
        navigation.Push(new CodeFolderScreen(one, "main", "/src"));
        navigation.Push(new BranchSheet(one, "main"));
        navigation.Switch("release/2.8");
        await Assert.That(navigation.Stack.SequenceEqual(
        [
            new PlaceScreen(Place.Code),
            new CodeFolderScreen(two, "main", "/"),
            new CodeFolderScreen(one, "release/2.8", "/"),
            new CodeFolderScreen(one, "release/2.8", "/src"),
        ])).IsTrue();
        navigation.Switch("other");
        await Assert.That(navigation.Top).IsEqualTo(new CodeFolderScreen(one, "release/2.8", "/src"));
    }

    [Test]
    public async Task A_saved_stack_comes_back()
    {
        var navigation = new Navigation();
        navigation.Go(Place.PullRequests);
        navigation.Push(new PullRequestScreen(4821, PullRequestTab.Comments, AllThreads: true));
        navigation.Push(new FileScreen(4821, "/src/a.cs", ThreadId: 7));

        navigation.Push(new WorkItemScreen(4120, WorkItemTab.Discussion));
        navigation.Push(new SearchScreen());
        navigation.Push(new SprintSheet());
        navigation.Push(new SprintFilterSheet());
        navigation.Push(new CodeFolderScreen(Guid.NewGuid(), "release/2.8", "/docs/C# och 100 %"));
        navigation.Push(new BranchSheet(Guid.NewGuid(), "main"));
        navigation.Push(new CodeFileScreen(Guid.NewGuid(), "main", "/a.cs", Line: 8, Offset: 200));

        var other = new Navigation();
        other.Restore(navigation.Save());
        await Assert.That(other.Stack.SequenceEqual(navigation.Stack)).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("not json")]
    [Arguments("[]")]
    [Arguments("[null]")]
    [Arguments("""[{"$type":"place","Place":9}]""")]
    [Arguments("""[{"$type":"pullRequest","Id":1}]""")]
    [Arguments("""[{"$type":"other"}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"place","Place":1}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"file","PullRequestId":1}]""")]
    [Arguments("""[{"$type":"place","Place":3},{"$type":"codeFolder","Branch":"main","Path":"/"}]""")]
    public async Task A_text_it_cannot_read_starts_at_my_work(string? saved)
    {
        var navigation = new Navigation();
        navigation.Restore(saved);
        await Assert.That(navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.MyWork) });
    }
}
