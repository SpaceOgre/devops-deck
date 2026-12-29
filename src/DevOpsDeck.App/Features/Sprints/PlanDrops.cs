namespace DevOpsDeck.App.Features.Sprints;

/// <summary>Where a drag over the rows of a Plan side would land (<see cref="PlanBoard.Drop"/> puts it there).</summary>
public static class PlanDrops
{
    extension(PlanBoard board)
    {
        /// <summary>Where a drag over a row would land, or null where it cannot go or would change nothing.</summary>
        public PlanDrop? DropAt(IReadOnlyList<int> dragged, PlanSide from, PlanRow over, bool lowerHalf)
        {
            ArgumentNullException.ThrowIfNull(dragged);
            ArgumentNullException.ThrowIfNull(from);
            ArgumentNullException.ThrowIfNull(over);
            if (board.SideOf(over) is not { Place: { IsFinished: false } place } side || board.Data is null
                || (ReferenceEquals(side, from) && board.OrderOffReason(place) is not null))
            {
                return null;
            }

            // Never among another story's tasks and bugs.
            var rows = side.Rows.ToList();
            var at = rows.IndexOf(over);
            var below = lowerHalf || over.IsChild;
            while (at > 0 && rows[at].IsChild)
            {
                at--;
            }

            return dragged.Contains(rows[at].Id) || (ReferenceEquals(side, from) && !board.Changes(dragged, place, rows[at].Id, below))
                ? null
                : new PlanDrop(side, rows[at].Id, below);
        }

        /// <summary>Whether a drag over <paramref name="over"/> on its own side leaves everything as it is: no drop, nothing refused.</summary>
        public bool LeavesAsIs(IReadOnlyList<int> dragged, PlanSide from, PlanRow over)
        {
            ArgumentNullException.ThrowIfNull(dragged);
            ArgumentNullException.ThrowIfNull(from);
            ArgumentNullException.ThrowIfNull(over);
            if (!ReferenceEquals(board.SideOf(over), from) || from.Place is not { IsFinished: false } place)
            {
                return false;
            }

            var story = over.IsChild ? over.Item.Snapshot?.ParentId ?? over.Id : over.Id;
            return dragged.Contains(story) || board.OrderOffReason(place) is null;
        }

        // Where the drop puts the dragged stories (one after another, as Drop does), against the order now.
        private bool Changes(IReadOnlyList<int> dragged, PlanPlace place, int anchor, bool below)
        {
            var (ids, _) = PlanRules.Ids(board.Data!, board.Places, board.Draft, place);
            var after = ids.Where(i => !dragged.Contains(i)).ToList();
            var index = after.IndexOf(anchor);
            if (index < 0)
            {
                return true;
            }

            after.InsertRange(index + (below ? 1 : 0), dragged);
            return !after.SequenceEqual(ids);
        }
    }
}
