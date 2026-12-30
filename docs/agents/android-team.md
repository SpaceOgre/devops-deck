# The phone app's team profile, deployments and releases

What a team profile adds to the phone app: two more tabs in Pipelines, and a page for a version. They only read; [starting a deployment](android-deploying.md), [tagging a version](android-tagging.md) and [answering an approval](android-writing.md#an-answer-to-an-approval) have pages of their own, which take the targets from here. Read
[android.md](android.md) first; its rules, [locks](android-writing.md#what-leaves-the-phone) and [requests per screen](android.md#what-a-screen-reads) hold here too.

## The team profile

A file exported on the computer (Settings › Team profile there), chosen on the page of its [project](android-projects.md) in Settings. `TeamProfile` and
`TeamProfiles` have the rules, `MainActivity` the picker.

- **Android's own list of files** opens (`ACTION_OPEN_DOCUMENT`): it gives the app that one file, and no permission is
  needed. The file is read once, off the UI thread, and never more than 512 KB of it. It is sent nowhere and is in no log.
- **The desktop's reader and checks** (`ProfileReader`) say what is wrong, with the line. A profile for another
  organisation, project or team is refused (one for [another of the phone's projects](android-projects.md#adding-changing-and-removing) is offered to that), and so is a file with the phone's token in it. A refused file changes nothing.
- **A file chosen while the app is locked** waits until it is open: the picker is another app, so the app may ask when it
  is back.
- **Kept** in the app's private files, one for each project by its id (`profiles/`), with the file's name and the date. It holds no secret, so it is not encrypted.
  "Remove the profile", Disconnect, and a start without a connection delete it.
- After "Change" to another team it is kept and not used, and Settings says why.
- **What was stored before the profile was chosen** was read for another one, and is not shown (`TeamPages.ShowStoredAsync`).
- **The two tabs, an approval and a deployment alone use it.** They have an `ActiveConnection` of their own (`PhoneSession.Use`), so every other screen
  reads and says the same with a profile as without one (`TeamPagesTests`): sprints have no phase, a work item no environments.

## The Pipelines place

Its tabs are Runs, Deployments and Releases, in that order. It opens on the tab used last, kept for each project
(`PhoneProject.PipelinesTab`, `PhoneApp.ShowPipelinesTab`), and on Runs when the profile no longer gives that one.
Without a profile there are no other tabs, and one line says that they need one; a tap opens the project's page in
Settings, where the profile is chosen, and its cross hides it for that project (`PhoneProject.ProfileLineHidden`). A
profile with neither targets nor versions takes the line away too.

## Deployments and Releases

Each tab is there only when the profile has what it needs, deploy targets or how versions are tagged; without either there
are no tabs, and Settings says what a profile would give. What they say is the desktop's, from Core: `LoadDeployments`, `DeploymentRules`,
`DeploymentCard`, `ReleaseGroups`, `EnvironmentLine`, `ReleaseAttention`, `VersionContentsWords`
([Deployments and Releases](deployments-releases.md), [the cards](deployment-cards.md)). Never a rule or a word of the phone's own.

**A target's state comes from one place**, `DeploymentOverlay.TargetsOf`, which the desktop's `DeploymentLists` calls too:
`DeploymentsPage.Targets` is its only caller here, and the cards, the cells, a version's page and the check that an approval
was answered all take it from there. Never `DeploymentRules.StateOfAll` on the list as it was read: an unfinished CI or pull
request build has every deploy stage pending, and would be "queued" for production and supersede what waits.

- **Deployments** (`DeploymentsPage`) has a card for each app and in it a row for each environment, in the profile's order:
  what runs there, and under it everything in flight and what went wrong. A target without a deployment among the runs
  read is "not known", and one [whose stage was run again](ways-to-deploy.md#a-stage-that-was-run-again) says since when. **A tap opens the run of the first line**, else the one that runs there (`DeploymentCard.RunId`); a
  run that was deleted opens nothing.
- **Releases** (`ReleasesPage`) has the sprints that matter now with their versions, and a column for each environment. Where
  the columns would take more than about half of the width (many or long names, the largest text), each environment is
  named under its version instead: no name is cut. An environment that went past a version says "skipped".
  A dash means that it is not deployed there or that it is not known; the version's page says which.
  "Updated" is the older time of the versions and the deployments. Opened sprints and older versions can be hidden again;
  what is in sight then stays in its place, or the nearest sprint left is at the top (`ListPlace`).
- **The head and calendar** over the list are the desktop's (`ReleaseHead`, `ReleaseCalendar`, `EnvironmentHistory`, in
  Core), from the sprints the page shows by itself; they read nothing of their own. The version of what comes next, what
  happens to it, a line on the version in test, and under them today, a row for each sprint with its phases and one for
  each environment with what ran there. An unknown time is left empty, and an environment names a version only when it is
  known. It folds to the first line and stays folded (`PhoneProject.CalendarFolded`), and like the desktop's starts
  folded with more than `ReleaseCalendar.UnfoldedEnvironments` environments. A row is a line of words and under it a bar
  over the whole width; a bar holds the version alone, and the Mondays stand under the bars (`CalendarView`). The line has
  the environment, what runs there, which parts, "since" and what waits. Where apps differ it says so ("different
  versions"), and what is not known is said so: never nothing.
- **A tap on a row opens its table** under the calendar (`CalendarTables`, in Core, the computer's too): a sprint's parts, freeze, expected release and
  tags; an environment's versions, newest first, and what failed. The same row or the cross closes it, another takes its
  place, and it stays through a read that says the same until its row is gone (`CalendarChoice`). The rows come from the
  data `ReleaseCalendar` gives (`CalendarRunning`, the days), never from splitting a sentence. A screen reader reads each
  row as one sentence, can press it, and is told when a table opens.
- **A line that is too narrow** (`CalendarFit`) leaves out "since" first, then puts the parts below, then what waits,
  which is never left out. Names are only cut short. A word in a bar that does not fit is not drawn; dates that would touch
  are left out by an even step.
- **When the deployments could never be read** the versions are there without columns, and a line says that it is not known
  where they are. Nothing then says "not deployed".
- **A roll-back** made by an old run while the app was closed can be missed, as on a desktop that starts without its lists:
  the lists hold the newest runs.
- **What is old says so.** After any read that failed, what was read or stored before stays, columns too, under a line with its
  time ("These are from yesterday 16:40.", "Where they are deployed is from 10:31."): `Old` of each page. A version's page
  says it also of what the phone kept, until the first read is in.
- **Pulling down** always reads everything: while another read runs, which may ask for the approvals alone, it waits for that
  one (`ReadTurn`).
- **A version** (`ReleasePage`): what needs attention, each environment, and its work items. "Look at it and answer"
  opens the approval, one button for each that waits for me. "Waiting for 2h" counts from the approval, and is left out
  when that is not known. No button here starts or answers anything.
- **Its work items** stand under those of the team's own backlog level, as on the desktop. The levels are kept for each
  connection, so `KnowLevelsAsync` takes them from the other screens' one, which reads them when none has. When that fails they
  are grouped by the standard types, and again at the next return.
- **A link to a version that no tag has** reads the tags once more before the page says so (`LookForAsync`), unless they were
  just read, and never again for that version.
- **Whose approval it is** comes only from the approvals read with the page or after it, by the approval's id. From storage,
  after a failed read, or without the right to read approvals, the pages say only that it waits.
- **A link** is a version only with a profile: the repository's page at a tag (`?version=GTv2.8.0`, without a path) when the repository
  is the profile's and the tag has its form (`LinkScreens`). Every other tag goes to the browser.

## Scopes and storage

- **No scope beside those the phone has** to read them ([to deploy](android-deploying.md#when-it-is-there) and [to tag](android-tagging.md#when-it-is-there) take one more each): Build (Read) for the deployments, Code (Read) and Work Items (Read) for the versions. A token
  without Build keeps the versions, and one without Code the deployments.
- **Stored**, with the switch and in the place of [the lists](android.md#what-is-stored): of the deployments the runs of the profile's
  pipelines (number, pipeline name, branch, commit id, tags, stages with their approvals' ids, times, web link, and the values
  a run was started with, which the profile's `when` compares), without who started them, as no screen says it; of the versions the tags, their dates and the sprints. What is in a version is kept in memory only, and whose
  approval waits is never stored.

## Trying it

A fixture build has no profile at its start. Push `fixtures/default/team.profile.json` to the emulator's Download folder and
choose it in Settings. `-p:PhoneFixtureFolder=<folder>` makes a fixture build of another set: `fixtures/two-projects` when left out. A set
may name `fixtures/default` and `fixtures/other-team` (`basedOn`, more projects), which are in the build beside it. `fixtures/runs-on-their-way` has the unfinished runs that
the default set lacks ([its runs](running-and-screenshots.md#another-teams-fixtures)).
