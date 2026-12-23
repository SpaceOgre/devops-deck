using DevOpsDeck.App.Features.Sprints;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>The plan's model: moves, back again, chains, order and dropping. Nothing of it sends or saves.</summary>
public class PlanDraftTests
{
    private static readonly PlanPlace _backlog = new("backlog", "Backlog", "P", IsBacklog: true);
    private static readonly PlanPlace _finished = new("22", "Sprint 22", @"P\Sprint 22", Guid.NewGuid(), IsFinished: true);
    private static readonly PlanPlace _s23 = new("23", "Sprint 23", @"P\Sprint 23", Guid.NewGuid());
    private static readonly PlanPlace _s24 = new("24", "Sprint 24", @"P\Sprint 24", Guid.NewGuid());
    private static readonly PlanPlace _s25 = new("25", "Sprint 25", @"P\Sprint 25", Guid.NewGuid());

    [Test]
    public async Task A_move_and_back_again_leaves_nothing()
    {
        var draft = new PlanDraft();
        var changes = 0;
        draft.Changed += (_, _) => changes++;

        draft.Move(Story(1, _backlog), _s24);
        await Assert.That(draft.Find(1)!.IsMove).IsTrue();
        await Assert.That(draft.Find(1)!.Name).IsEqualTo("User Story 1");

        draft.Move(Story(1, _backlog), _backlog);

        await Assert.That(draft.IsEmpty).IsTrue();
        await Assert.That(changes).IsEqualTo(2);
    }

    [Test]
    public async Task Moving_to_where_it_is_changes_nothing()
    {
        var draft = new PlanDraft();
        var changes = 0;
        draft.Changed += (_, _) => changes++;

        draft.Move(Story(1, _backlog), _backlog);
        draft.Move(Story(1, _backlog), _finished);

        await Assert.That(draft.IsEmpty).IsTrue();
        await Assert.That(changes).IsEqualTo(0);
    }

    [Test]
    public async Task A_chain_of_moves_keeps_the_first_place_as_the_origin()
    {
        var draft = new PlanDraft();

        draft.Move(Story(1, _s23), _s24);
        draft.Move(Story(1, _s23), _s25);

        await Assert.That(draft.Count).IsEqualTo(1);
        await Assert.That(draft.Find(1)!.Story.Place).IsEqualTo(_s23);
        await Assert.That(draft.Find(1)!.Target).IsEqualTo(_s25);

        draft.Move(Story(1, _s23), _s23);
        await Assert.That(draft.IsEmpty).IsTrue();
    }

    [Test]
    public async Task A_story_someone_else_moved_comes_from_where_it_is_now_when_moved_again()
    {
        var draft = new PlanDraft();
        draft.Move(Story(1, _backlog), _s25);

        draft.Move(Story(1, _s23), _s24);

        await Assert.That(draft.Find(1)!.Story.Place).IsEqualTo(_s23);
        await Assert.That(draft.Find(1)!.Target).IsEqualTo(_s24);
    }

    [Test]
    public async Task A_place_in_the_order_is_kept_and_put_back_it_leaves_the_draft()
    {
        var draft = new PlanDraft();

        draft.Place(Story(3, _backlog), _backlog, 0, [1, 2, 3], [1, 2, 3]);

        await Assert.That(draft.Find(3)!.IsPlaced).IsTrue();
        await Assert.That(draft.Find(3)!.IsMove).IsFalse();
        await Assert.That(draft.Order("backlog", [1, 2, 3]).Ids).IsEquivalentTo([3, 1, 2], CollectionOrdering.Matching);

        draft.Place(Story(3, _backlog), _backlog, 2, [3, 1, 2], [1, 2, 3]);
        await Assert.That(draft.IsEmpty).IsTrue();
    }

    [Test]
    public async Task A_story_moved_in_and_placed_where_it_would_be_anyway_needs_no_order_request()
    {
        var draft = new PlanDraft();

        // Over the last place of Sprint 24, where a story moving in is listed anyway.
        // Its rank is between 1 and 2, where it is listed once moved.
        draft.Place(Story(9, _backlog), _s24, 0, [1, 2], [1, 9, 2]);
        await Assert.That(draft.Find(9)!.IsPlaced).IsTrue();

        draft.Place(Story(9, _backlog), _s24, 1, [9, 1, 2], [1, 9, 2]);

        await Assert.That(draft.Find(9)!.IsPlaced).IsFalse();
        await Assert.That(draft.Find(9)!.IsMove).IsTrue();

        // Last is not where its rank puts it: that needs an order request.
        draft.Place(Story(9, _backlog), _s24, 2, [1, 9, 2], [1, 9, 2]);
        await Assert.That(draft.Find(9)!.IsPlaced).IsTrue();
    }

    [Test]
    public async Task Stories_moved_together_raise_one_change()
    {
        var draft = new PlanDraft();
        var changes = 0;
        draft.Changed += (_, _) => changes++;

        using (draft.Batch())
        {
            draft.Move(Story(1, _backlog), _s24);
            draft.Move(Story(2, _backlog), _s24);
        }

        await Assert.That(changes).IsEqualTo(1);
    }

    [Test]
    public async Task Several_placed_stories_keep_the_order_shown()
    {
        var draft = new PlanDraft();

        draft.Place(Story(3, _backlog), _backlog, 0, [1, 2, 3, 4], [1, 2, 3, 4]);
        draft.Place(Story(4, _backlog), _backlog, 1, [3, 1, 2, 4], [1, 2, 3, 4]);

        await Assert.That(draft.Order("backlog", [1, 2, 3, 4]).Ids).IsEquivalentTo([3, 4, 1, 2], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_placed_story_whose_neighbours_are_gone_is_last_and_named_as_lost()
    {
        var draft = new PlanDraft();
        draft.Place(Story(4, _backlog), _backlog, 2, [1, 2, 3, 4], [1, 2, 3, 4]);

        // The one before it is gone: it goes before the one after.
        var (ids, lost) = draft.Order("backlog", [1, 3, 4, 5]);
        await Assert.That(lost).IsEmpty();
        await Assert.That(ids).IsEquivalentTo([1, 4, 3, 5], CollectionOrdering.Matching);

        var gone = draft.Order("backlog", [4, 5]);
        await Assert.That(gone.Lost).Contains(4);
        await Assert.That(gone.Ids).IsEquivalentTo([5, 4], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_story_moved_but_not_placed_comes_from_where_it_arrived()
    {
        var draft = new PlanDraft();
        draft.Place(Story(9, _backlog), _s24, 0, [1], [1]);

        draft.Arrived(9, _s24.Path);

        await Assert.That(draft.Find(9)!.IsMove).IsFalse();
        await Assert.That(draft.Find(9)!.IsPlaced).IsTrue();
        await Assert.That(draft.Find(9)!.Story.Path).IsEqualTo(_s24.Path);
    }

    [Test]
    public async Task Remove_and_clear_drop_stories_and_their_places()
    {
        var draft = new PlanDraft();
        draft.Place(Story(2, _backlog), _backlog, 0, [1, 2], [1, 2]);
        draft.Move(Story(5, _backlog), _s24);

        draft.Remove(2);
        await Assert.That(draft.Count).IsEqualTo(1);
        await Assert.That(draft.Order("backlog", [1, 2]).Ids).IsEquivalentTo([1, 2], CollectionOrdering.Matching);

        draft.Clear();
        await Assert.That(draft.IsEmpty).IsTrue();
    }

    [Test]
    public async Task A_story_that_was_sent_stays_the_neighbour_of_those_placed_after_it()
    {
        // [a, s1, s2, s3, b]: s1, s2 and s3 are placed between a (10) and b (20), and s1 is sent.
        var draft = new PlanDraft();
        draft.Place(Story(1, _backlog), _backlog, 1, [10, 20, 1, 2, 3], [10, 20, 1, 2, 3]);
        draft.Place(Story(2, _backlog), _backlog, 2, [10, 1, 20, 2, 3], [10, 20, 1, 2, 3]);
        draft.Place(Story(3, _backlog), _backlog, 3, [10, 1, 2, 20, 3], [10, 20, 1, 2, 3]);

        draft.Leave(1);

        // The next read has s1 where it was sent, s2 and s3 where they were.
        await Assert.That(draft.Order("backlog", [10, 1, 20, 2, 3]).Ids).IsEquivalentTo([10, 1, 2, 3, 20], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_story_that_was_only_moved_and_sent_stays_the_neighbour_too()
    {
        var draft = new PlanDraft();
        draft.Move(Story(9, _backlog), _s24);
        draft.Place(Story(2, _s24), _s24, 2, [1, 2, 9, 3], [1, 2, 9, 3]);
        draft.Place(Story(2, _s24), _s24, 2, [1, 2, 9, 3], [1, 2, 9, 3]);
        draft.Place(Story(3, _s24), _s24, 2, [1, 9, 3, 2], [1, 2, 9, 3]);

        var before = draft.Order("24", [1, 2, 9, 3]).Ids;
        draft.Leave(9);

        await Assert.That(draft.Order("24", [1, 2, 9, 3]).Ids).IsEquivalentTo(before, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_placed_story_whose_nearest_neighbour_left_goes_after_the_one_before_that()
    {
        var draft = new PlanDraft();
        draft.Place(Story(5, _backlog), _backlog, 2, [1, 2, 3, 4, 5], [1, 2, 3, 4, 5]);

        var (ids, lost) = draft.Order("backlog", [1, 3, 4, 5]);
        await Assert.That(lost).IsEmpty();
        await Assert.That(ids).IsEquivalentTo([1, 5, 3, 4], CollectionOrdering.Matching);
    }

    private static PlanStory Story(int id, PlanPlace place) => new(id, "User Story", "An invented story", place.Path, place);
}
