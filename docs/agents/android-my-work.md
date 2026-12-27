# My work on the phone

A part of [the phone app](android.md), which says what My work reads and what is stored.

## The page

Short on purpose: four numbers, then what needs you, then what you work on. The order, the cuts and the words are one rule
without screens, `MyWork.Of` in `DevOpsDeck.Phone/Lists` (`MyWorkTests`, `ReadyToCompleteTests`); `MyWorkView` only draws it.
It asks for nothing that the lists and [the runs](android.md#what-my-work-has-of-them) did not.

- **A card about a new version** stands above the numbers, in a released app ([On the phone](updates.md#on-the-phone)).
- **The numbers** are To review, My PRs, Work items and Failed runs, and each opens its whole list. A number that is not
  known (not read, or refused) is a dash, and TalkBack says "not read": never 0. At the cap of the failed runs it is "10+".
  With large text they stand two by two (`NumberBoxes`).
- **Needs you** counts everything, also what is folded, in this order: approvals (longest waiting first), your failed runs
  (the newest first), your stuck pull requests, your pull requests ready to complete, reviews (oldest first by when opened).
  At most 3 of a kind, 2 reviews, then a line such as "6 more to review" that opens the whole list. Nothing is cut without
  that line. A pull request is in one group only.
- **A count that may be short says so**: "+" after the number in the heading, "At least" before a "more" line, and a last
  line in the whole list (`MyWork.OnlySoMany`). So at the 10 failed runs and the 25 approvals that are read, when the
  project's approvals were cut, and when some of your pull requests were not checked (only the newest 50 have their checks
  read), which a line under the heading says.
- **An approval** opens [its page](android-writing.md#an-answer-to-an-approval), and is gone from the list once it is answered.
- **What is not known** stands right under the heading: approvals or failed runs that could not be read (`MyRuns.Missing`).
- **Stuck** (`PullRequestRow.Stop`): yours, active, not a draft, and the first of: merge conflicts, a failed required check,
  an expired required check, rejected, waiting for the author. A failed optional check alone, or waiting for others, is not
  stuck.
- **Ready to complete** (`PullRequestRow.ReadyToComplete`) is said only when all of this was read and holds: yours, active,
  not a draft, no auto-complete, not in a merge queue, merges cleanly without conflicts, approved, no unresolved comment, and
  every required check succeeded and is not expired. Not loaded or unknown is not ready. It is never said from a row that
  is stored: only from a read of now.
- **Working on** is your work items whose state's category is in progress or resolved (from the process, never a state's
  name), the last changed first, at most 5 and then "N more". Those not started are only in the whole list.
- **"Nothing needs you."** only when the pull requests with their details, the approvals and the failed runs were all read now
  and the approvals were not cut. Otherwise the page says that it reads, that not everything could be read, or to pull down.
- **A whole list** (`MyListScreen`, `MyListView`) is a page of its own, so Back returns to My work at the same place: To
  review (the oldest first), my pull requests, my work items (All, Working on, Not started), my failed runs and the
  approvals. Work items and failed runs have share and the browser, to the web's "assigned to me" and runs pages. In
  my pull requests the stuck and the ready have the reason of "Needs you" as their badge (`MyWork.InMyList`).
- **What is stored is read again** on My work however new it is (`Load.IsDueOrStored`): "ready" and "Nothing needs you" are
  of a read of now alone, so a restart within the 2 minutes would leave them out. The stored rows show meanwhile.
