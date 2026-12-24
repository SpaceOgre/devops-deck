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

    [Test]
    public async Task A_tab_is_not_a_step_back()
    {
        var navigation = new Navigation();
        navigation.Push(new PullRequestScreen(4821));
        navigation.Replace(new PullRequestScreen(4821, PullRequestTab.Files));
        navigation.Back();
        await Assert.That(navigation.Top).IsEqualTo(new PlaceScreen(Place.MyWork));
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
