# Creating a tag

The dialogs that create a tag in a repository: a version's from the Releases page, and any other from the palette, a run or a
completed pull request. The root [AGENTS.md](../../AGENTS.md)
rules apply: read it first. What a version is, its pattern and its branches are in
[Deployments and releases](deployments-releases.md); a tag may start a deployment, so
[Every way to production](ways-to-deploy.md#every-way-to-production) has its row.

## What must stay true

- **A tag that exists is never moved, replaced or deleted.** The client has no call for it: `GitClient.TagBody` always
  sends an old object id of zeros (`GitTagsTests`), and there is no Undo. The toast says that a tag is removed in the browser.
- **The dialog is the confirm.** Everything that will happen is said above its button (`TagForm.SummaryText`,
  `TagForm.StartsText`): the name, the repository, the commit with its title and branch, the message or that there is
  none, and that pipelines may start. It has no key of its own.
- **Only a press meant for it creates a tag** (`CarefulPress`, on the dialog's button and on Create without the message):
  never Enter, never the second half of a double click, nor a press that began while the button said something else (the
  list's Use stands where Create does) or within a double click's time of that. A click does, and Space pressed on the
  button itself, for who uses the keyboard. Opened again, the dialog starts in the message box, never on a button.
- **Nothing is read before it opens**, and nothing is sent that was not looked at again right before (below).
- **One request is sent, once.** Without a clear answer the tag is read, and the notice says whether it is there.
- **Not known is never taken for harmless**: when it cannot be told what a tag deploys, it is guarded as production. One
  exception, the typed name only: [When no name is typed](#when-no-name-is-typed).
- **A message is left out only when the user says so**, and never cut. A tag with one needs a wider token
  ([The message](#the-message)).
- Never in the log: a tag's name, its message, a branch's name, a commit's title.

## The parts

| Part | What it does |
|---|---|
| `Features/GitTags/` in Core | `TagReads` (every read), `GitTagNames` (git's rules for a name), `CommitBuild` (a commit's build), `TagCommit`, `EarlierTagChoice` and `TagTyping` ([When no name is typed](#when-no-name-is-typed)), `TagEffects` (what it starts and deploys, in words), `TagWords` (a refusal in words). [The phone](android-tagging.md) tags the next version with them |
| `Features/GitTags/` in the app | `TagForm` (the dialog, whatever kind of tag), `TagBranchField`, `TagCommitPicker`, `CreateGitTag` (the request, its answer in words), `TagContext` (what opening one needs) |
| the same, for any tag | `GitTagForm`, `TagRepositoryField`, `NewGitTag` (opens it), `TagsAlike` in Core (which tags are named like a name) |
| the ways in to it | `GitTagsFeature` (the palette), `TagPipelineRun` (a run), `TagMergeCommit` (a pull request): whether it can be tagged, and where the dialog starts |
| `Features/Releases/` | `VersionTagChoices` (the versions offered on a branch, what is odd about a name), `VersionTagForm`, `TagVersion` (opens it) |

**Ways in to a version**: **Tag v2.9.0…** on a version that is not tagged yet (`tag-version`; not on one whose version before it is
missing too), **New tag…** in the page's toolbar and "Releases: new tag…" in the palette (`new-tag`). The repository, the
tag's form, main and the release branches are the profile's `versioning`; a name is made with `VersionNames.TagName`, never
with a "v" in the code.

**Ways in to any tag** (`new-tag`, no key: it may start a deployment):

- **New tag…** in the palette, on every page and without a profile. With several projects each has its own, "New tag in
  Billing Engine…", the one shown first: a tag is sent with its project's connection, so the project is chosen before the dialog.
- **New tag…** in More on a run: its repository, branch and commit. Off, with the reason, for a run of a pull request (its
  commit is on no branch) and for one whose code is not in Azure Repos. A run of a tag starts on the default branch.
- **New tag…** in More on a completed pull request: its merge commit on the branch it was completed into.

## The version dialog

- **Branch**: main and the release branches first (`VersionTagChoices.Order`), then the others. On main the next version
  and the next major one are offered, on a release branch its next patch, by the tags as they are when the dialog opens.
  Any other branch offers none, and a name is typed (**Other…**).
- **Another branch keeps what the person chose**: a typed name always (also one typed where the dialog itself chose Other), a picked version when it is offered there too, a
  picked commit when it is on that branch. What does not fit is replaced, and the dialog says what by what. When the branch
  the dialog was opened for is gone, its version stays as a typed name and the field says that there is no such branch.
- **A name that is odd is allowed**, and said: another form than the profile's (the Releases page will not show it), another
  line than the release branch's, lower than a version there is. So is main's next version when its release branch is cut
  already: it stays offered, as only the team knows whether the first version is tagged before or after the branch, and
  the dialog names the branch. When there are more tags than are read (`GitClient.MaxTags`) it says so. A name that exists, or that git refuses, is not.
- **Commit**: the branch's newest, or one from the list (50 at a time, searched among those read). What looks like an id, 7 to 40
  digits, means that commit: looked up when it is not among them, it must be on the branch, and it comes first; a title that
  holds the id comes after it and is never highlighted for it. The dialog says when the chosen commit has a tag already, and
  when it has nothing new since the version before. The list stands in the place of the fields, the dialog's own
  button uses the commit meanwhile (`TagForm.Review`), and Esc goes back.
- **Its build** (`CommitBuild.Of`): the newest finished run of **each** pipeline on that commit, a failed one first. Only
  the chosen branch's runs are read, so a commit that was built on another one says "no build of this branch", and that
  only when every run since the commit is among those read (200), else "not read". "Passed" needs the same, as an
  older run may have failed; there is no request for one commit's runs. A run of a pipeline the profile deploys with is no
  build, unless a push starts that pipeline. A failed or unfinished build is said at the top of the dialog, and never stops anything.
- **What the tag starts** (`TagReads.StartedByAsync`): the pipelines that the newest version's tag started, by the push or
  through another pipeline. A tag that started no pipeline the profile deploys tags with (too new, or its runs are
  deleted) gives way to the one before, three at most; a run started by hand does not count, as the tag did not start it.
  When none tells, or the runs cannot be read, every target the profile
  deploys tags to is listed, if production is among them, with those of what was seen to start, and the dialog says that it is not known.
  A target whose `when` names a parameter that the run did not give, and that has no default in the profile, is listed: it may
  have any value (`DeployGuards.TagTargets`). Each target is listed with what runs there now, by the guards of
  [Ways to deploy](ways-to-deploy.md): production makes the button red, and an older version, or one that cannot be compared,
  needs the environment's name typed, except as under [When no name is typed](#when-no-name-is-typed). A line under the box's
  label says why it is asked (`ActionForm.RequiredNameWhy`).

## When no name is typed

The user's decision (2026-12-28). It loosens a guard on the way to production, so it is pure functions in Core with a test
for each case: which tags are looked at (`EarlierTagChoice`, `EarlierTagChoiceTests`) and what they show (`TagTyping`,
`TagTypingTests`). The same rule holds in both dialogs.

**Which tags are looked at**, for the name as it is now (the new name itself never):

- the tags named like it, the highest three: the versions when it is a version of the profile's form, else `TagsAlike`'s;
- for a version, also the nearest existing version below it, so a hotfix is compared with its own line;
- when fewer than three are named like it, the highest versions fill up to three, then the other tags as they are listed.

The name of production is not typed when **all** of this holds:

- all of those tags' runs were read, and the repository's tags were all listed;
- there are three of them or more (`TagReads.EarlierTags`);
- none of them has a run that was not started by hand. A run of the reason `manual` or `userCreated` is not something the
  tag started: many teams deploy by hand from a version's tag. Any other reason, an unknown or a missing one keeps the guard;
- the newest of those **named like it** was made less than 14 days ago, so their runs cannot have been cleaned away; tags
  of another kind never make up for old ones of its own. Only when none is named like it (the first of its kind) does the
  newest of all that are looked at count.

What the dialog **says** an earlier tag started, and which targets it lists, goes by the tags named like it only; the others
only decide the typing. A tag with a message says when it was made. One without has only its commit's date, which it cannot
be older than; a date that cannot be read, or lies ahead, is not known. The runs and the dates are read when the name is
compared with other tags than before, once typing pauses, and nothing is skipped until both are there: "Reading what the tag
may start…". The targets are still listed, the button stays red, the warnings stay and name the tags that started nothing.
Anything else asks as before, and no other guard is affected (Deploy, Redeploy, Roll back, approvals).

**Assumed, not covered**:

- Azure DevOps keeps the runs of two weeks (a project's retention can be set shorter, and a run can be deleted by hand).
- A run a tag starts is found among this repository's runs of the tag's ref. A pipeline of **another** repository with a tag
  trigger on this one (a repository resource) is not, so its tags look as if they started nothing.
- A tool that queues a run in reaction to a tag looks like a run started by hand.
- Runs that the token may not see (a pipeline without "View builds") look like none.

## The dialog of any tag

What is not said here is as in the version's: the commit, its build, the message, the guards, and what is looked at last.

- **Repository**: any of the project's that is not disabled, read once for the whole app (`ProjectRepositories`). Another one
  clears everything chosen in the one before it, but the name and the message.
- **Branch**: the default one first, then by name. No branch is known to be a release's here.
- **A repository or branch that another one begins with** (`app` beside `app-web`) counts once typing pauses.
- **Name**: typed. No form is suggested or missed: the app knows no team's rule for such names. Without regard to capitals, one that
  exists is not allowed.
- **The commit it was opened for is meant itself** (`TagCommitPicker.Want`): when its branch has moved on nothing asks again.
  When it is not on the branch, none is chosen and the dialog says so; the newest is never taken in its place.
- **What it starts** is told by the last tags named like it (`TagsAlike`): the same beginning up to the first digit, or up to
  the last separator. It is read when typing pauses, again only when the name is compared with other tags. Until it is read nothing is said of what the
  kind before started or deploys: "Reading what the tag may start…".
- **What it deploys** (`TagReads.DeploysElsewhereAsync`): the profile does not say which repository a target is built from, so
  the definition of each pipeline that deploys tags is read. When all of them build other repositories, no target is
  listed. When one builds this repository or cannot be read, or this is the repository the versions are of, it is as for a
  version: not known is guarded as production.
- **Not covered**: a pipeline that builds another repository but is started by this one's tags (a repository resource with a
  tag trigger). It is not seen until one of the last three tags like it has started it; then it is guarded. "Pipelines that start on a new tag will start" is always said.
- The Releases page is not told of a tag made here: it shows it at its next read.

## The message

A tag with a message is an annotated tag: another endpoint and a wider scope (`TokenScopes.TagMessages`), which also lets a
token create and manage repositories. The app never needs it and cannot see whether a token has it.

- A version's box starts with "Version 2.9.0" (any other tag's is empty) and follows the version until it is edited.
- At most 4,000 characters, the app's own limit: a longer one is said, never cut. Its lines are sent with `\n`.
- **Refused** (403 or 401 that does not name a permission; the scope is then the likely reason, and said so: the dialog read with the same token right before, so the token itself is accepted): the dialog opens again with everything as it was, says why, and
  has **Create without the message** as a button of its own, off with its reason while the dialog's own button is off. The
  message stays in its box until the tag without it is created (`ActionForm.AsksAgain`,
  [Actions](actions.md#a-form-that-asks-again)). The refusal is kept with the token's other seen writes, and the box then
  starts empty with a line that says why, in the project it was refused in only.
- **A tag without a message** that is answered with 401 says nothing about a scope: it is said as such, and nothing is kept.
- **A missing permission** ("Create tag" of the repository) is told apart (`TagWords.IsPermission`, and the plain
  tag's `updateStatus`): no scope helps, so it is never kept as a refused scope.

## Right before sending

In this order; the first that fails sends nothing. The second and the fifth open the dialog again as it is now, so neither
blocks for good:

1. The connection and the profile are the dialog's.
2. What the tag deploys and what runs there is the same (production is read right then, and what the last tag started when
   it could not be read before; still unreadable, the tag is created as one that goes to production).
3. No tag has the name, without regard to capitals: it says on which commit, and who made it when it has a message.
4. The branch still exists and holds the commit.
5. The branch's newest commit is the one that was shown, when the newest was chosen. If it moved, the dialog opens again:
   its button still means the commit that was chosen, and **Take the newest** is a button beside; the list is read again and the commit is not called the newest. It never moves along.

What the dialog says after it opened again goes when another commit is chosen, or, for the deploys, another version too.

Then the request, then the tag is read: its commit must be the chosen one. The page reads its tags again and selects the
new version; the dialog of any tag offers **Open** (`TagAddress`), which is the tag in the browser.

## Requests

A version's dialog:

| When | Requests |
|---|---|
| Before the dialog | none |
| It opens | all tags (in a repository with more than `GitClient.MaxTags`, the versions' by what they begin with too), branches, commits, the branch's runs, the runs of the newest version's tag (5; one or two more when it has no deploy; more for another earlier tag that is looked at; and the dates of the looked-at tags, one request each, when none of them has a run that was not started by hand), then what is in it: the commits in batches, and the work items' link query and titles |
| The tag may deploy one of the profile's targets | the deployment lists, when typing pauses and they were last read over a minute ago. The dialog holds them from the first time until it closes (`ITagDeploys`), so they are also polled as for a page that is not shown |
| Another branch | commits, its runs, what is in it; whether the commit the person picked is on it, when it is not among those read |
| Another commit | what is in it (none for one that is the version before itself); a pasted id: the commit, and whether it is on the branch |
| Create | the deployments again (production only), the last tags' runs when they could not be read, tags, the branch, whether the commit is on it (only when it is not the newest), the write, the tag |

The dialog of any tag, where it differs:

| When | Requests |
|---|---|
| It opens from the palette | the project's repositories, unless they were read lately |
| A repository is chosen, or known from a run or a pull request | branches, commits, the branch's runs, tags (4); whether the commit it was opened for is on the branch, and the commit, when it is not the newest or among those read |
| A name is typed that is compared with other tags than before | the definition of each pipeline that deploys tags, once for the repository, then the runs of the tags it is compared with, once each; when none has a run that was not started by hand, when each was made (one each) |

## Documented and assumed

Read on Learn 2026-12-24 (REST 7.1); nothing was tried.

- Documented: Annotated Tags - Create needs `vso.code_manage`, Refs - Update Refs `vso.code_write`. Refs - Update Refs answers
  200 also when it refuses, with `success` and `updateStatus` for each ref.
- Assumed: that Annotated Tags - Create refuses a name that exists, and never moves it. The name is looked up right before.
- Not known: whether it refuses a token without the scope with 403 or with 401; both are taken alike. Such an answer that names no permission
  (`TF401027`, a `NeedsPermission` type) is taken as most likely the scope's.
- Assumed: that Commits - Get finds a commit by the first 7 or more digits of its id; one that is not found or not unique
  is said so.
- Assumed: that a completed pull request's `lastMergeCommit` is the commit it made on its target branch. The dialog looks for
  it on that branch, so another one would be said, not tagged.
- Assumed: that a tag's name may differ from another only in capitals on the server, so the app compares without them.
- Assumed: that Builds - List takes `branchName=refs/tags/{name}`, and that a run a tag started has the reason
  `individualCI` or `batchedCI`, one another pipeline started `buildCompletion` or `resourceTrigger`,
  with the tag as its branch.

## Fixtures

`tools/fixtures/make_tags.py` writes `fixtures/default/tags/` and its lines in the manifest: main with a built newest commit
and a failed one under it, a release branch whose newest did not build, one without builds, a commit that is on another
branch only, and what `v2.8.0` started; docs-site, with the merge commit of !4760 and tags that are no versions; and the
commit of run 9124. `make_other_team.py` writes both repositories of the other team, whose dialogs are stops in
`OtherTeamTour`. An answer does not change with what was sent, so a new version does not show in the
list afterwards. The refusals, a name taken in between, a moved branch and a lost answer are the tests' own
(`VersionTagFormTests`, `GitTagFormTests`).

`--action`: `select-version:v2.9.0,tag-version` or `new-tag`, then `branch:<name>`, `version:<name>`, `commit:<id>`,
`message:<text>`, `commits` (opens the list). Any other tag: `select-run:<id>,new-tag`, `open-beside:pullrequest:4760,new-tag`
or `palette:New tag,palette-enter`, then `repository:<name>`, `name:<name>` and the same.
