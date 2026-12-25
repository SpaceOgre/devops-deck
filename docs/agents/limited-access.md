# Limited access: what a person may not see

A person who may not see all of a project (a product owner without the code and the pipelines) gets an app without those
pages and blocks, not one with errors. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## When something is left out

- **An area** (`AccessArea`, in Core) is what is left out together, known by its one main read: the code
  (`git/pullrequests`), the runs (`build/builds`), the approvals (`pipelines/approvals`), the work items (`wit/wiql`),
  the repositories (`git/repositories`, for Releases), the wiki (`wiki/wikis`) and the variable groups
  (`distributedtask/variablegroups`, for [the Library](library.md), a view of the Pipelines page).
- **The rule** (`AccessRefusals`, tested case by case): the same list's main read answered 403 twice in a row. A rejected
  or expired token (401, a sign-in page), a 404, throttling, a server's problem and no answer never count, and each starts
  the count again. A 403 for one pull request, pipeline or repository has another address, so it does not count either.
- **An area with an optional scope of its own** (`AccessArea.HasOwnScope`: the Library) is also left out for a token without that
  scope, which is answered 401 as a rejected one is. After one such answer `AccessKeeper` asks who the token belongs to
  (`connectionData`, which needs no scope): answered, only the scope is missing; refused too, the list keeps its error. A new
  token asks again, as for every area.
- **An empty answer hides nothing**: the page then shows its own empty text. See
  [what is documented](#what-is-documented-and-assumed).
- **A list that reads chosen pipelines** (the deploy targets, the project's runs) sets
  `SyncSourceOptions.ReadsPartOfArea`: all the chosen ones may be closed while others are open. After its second refusal
  one read without a choice (`AccessProbe`) decides.
- A list says which area its read belongs to with `SyncSourceOptions.Area`; `SyncEngine.ReadEnded` tells `AccessKeeper`
  how each such read ended. The list of pipelines sets none: Azure DevOps has a permission of its own for it. **A new list
  of one of these areas sets it too.**
- The counts of an area start again (`AccessRefusals.Forget`) when it is shown again and when `AccessProbe` got no answer:
  two new refusals then count, so it is neither forgotten nor asked for at every poll.
- While an action is confirmed or sent, or something unsent is written (`AccessKeeper.IsHeld`, set by the window), a
  refusal waits, so nothing is taken from under it.

## What is kept, and asked again

`AccessSettings` (`access` in `settings.json`, and `moreAccess` for the projects beside the first) holds, for one organisation, project and person: the refused areas and when,
what is shown anyway, and for which areas home's line was closed. It is a state beside the user's own `pages`, which it
never changes. A refusal that could not be saved waits for the next read that ends. Another connection does not read it. Each [project](projects.md#adding-and-removing-a-project) has its own, and one that refuses
leaves nothing of another out. Disconnect removes all. The log names the area only.

With nothing refused `AccessKeeper` sends nothing. Otherwise it sends **one request per refused area** at each start after
the first frame, when the token or connection changes, and on "Check again". An area that answers is back at once; no
answer changes nothing, and Settings says why it could not be checked. In between a refused area is not polled.

**Nor is it read by a page of another area**, while its own page or block is not shown anyway
(`DeploymentsFeature.IsLeftOut`, `PipelinesFeature.AreApprovalsLeftOut`). A new lease on such a list asks the same, and
follows the settings while it is held:

- The Deployments page without the approvals has no panel of them, and the deploy targets' own read leaves out the pending
  approvals (`SyncEngine.IsRefused`).
- Home's approvals without the runs: the targets are not read, so an approval of a pipeline they cover cannot be answered
  and says why ([Never answered blind](deploy-approvals.md#never-answered-blind)).
- The Releases page without the runs shows no deployments and one line that says so. A work item's Environments section is
  left out without the runs or the repositories.
- **Still read**: what a person asks for by acting. A rerun's and an approval's comparison at Confirm read the targets
  whatever is known (`DeployTargetSource`), because a guard that is not read must stop the action.

## Where it shows

- **Pages**: `PageDefinition.Area`. A page left out is absent like one that is off
  ([Shell](shell-and-panes.md#shell)): `FeatureRegistry.IsShownIn` is both. A shown page that is left out gives the start
  page, and the footer says why.
- **Home**: `HomeBlock.Area`. A block goes and comes back in place (`MyWorkViewModel` adds and removes its panel), so what
  is being read stays. One line (`LeftOutLine`) names what is left out, not what the user turned off; Why? opens
  Settings › Pages, and the × hides it until the set changes. With every block left out and the line closed, one muted
  text says why home is empty (`MyWorkViewModel.AllLeftOut`).
- **With several projects** a page is left out in the project that refuses it and [stays in the others](projects.md#the-project-a-page-shows); home's blocks
  follow each its own project. The line and Settings › Pages name the project, and Show anyway is for that one.
- **Settings › Pages**: a row left out says why and when, with Show anyway in place of its switch. The page then shows with
  its normal error, and "Leave out" undoes it. Check again shows only while something is refused, and
  its row names every refused area, also one that no row shows (the approvals with their block turned off).
- **Notifications**: `NotificationFeed.Area`. A kind of a refused area holds no lease, also while its page is shown anyway,
  and its first check when it is back is silent, as for a kind just turned on.
- **Items by id**: `ItemKindDefinition.Area` and `WebAddress`. A tab whose item was never read and is refused
  (`ItemRefusals`: a 403, or a 404 while its area is refused) shows a short explanation and Open in browser. The browser
  gets the link it was opened by, else the kind's address of the id; a pull request known by its number alone has none,
  since its address needs the repository.

## The fixture set

`fixtures/work-items-only` ([fixture mode](running-and-screenshots.md#fixture-mode-and-app-arguments)) is a person who may
only see work items. Its manifest is `"basedOn"` the default folder, answers 403 to every address with a part in
`"refused"`, and `"leftOut"` names the areas known as refused from an earlier start: without it the app starts as at a
first refusal. `--action check-access` is "Check again". `AccessRefusalsTests`, `AccessSettingsTests`, `LimitedAccessTests`,
`RefusedListsTests` (one area alone refused) and `LeftOutLineLayoutTests` cover it.

## What is documented and assumed

- Documented for the REST API as a whole: 401 is a failed or missing sign-in, 403 a missing permission, 404 something that
  does not exist or may not be seen. A Stakeholder in a private project has no access to Repos.
- **Not documented**: which of these, or an empty list, each main read answers (the project's pull requests, its runs, the
  pending approvals, a WIQL query, the repositories, the wikis, the variable groups). A 403 is assumed for all seven. With an empty list or a 404 nothing
  is left out, and the page looks as it did.
- Assumed: a token without the scope answers 401, which is not taken as a refusal but for an area with its own scope; and the list of pipelines follows a
  permission of its own (View build pipeline, beside View builds).
