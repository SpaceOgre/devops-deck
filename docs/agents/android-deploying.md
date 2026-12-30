# Deploying from the phone

Deploy, Redeploy and [Roll back](#roll-back) of the [team profile](android-team.md)'s targets. **Tag…** in Releases, behind the same switch, is [a page of its own](android-tagging.md). Read [Writing on the phone](android-writing.md) first: its three locks and its
send step hold here. What a plan is and what every way to production checks is the desktop's, from Core: [Ways to deploy](ways-to-deploy.md).

## When it is there

- **Start deployments** in Settings, for each project, off at first (`PhoneProject.StartDeployments`). Turning it on asks for the fingerprint or the
  screen lock (`PhoneApp.TurnDeploymentsOnAsync`); a phone without a screen lock cannot turn it on. It is shown for a project whose
  profile has deploy targets or versions, and where it is on. **Off** there is no button, no request and no scope asked for, and the guard refuses the address.
- It needs **Build (Read & execute)**, the one scope beside Build (Read), and Settings says what that means: Azure DevOps cannot limit it to some
  pipelines. The app names it only while the switch is on (`WriteScopes`).
- The three dots of a row (`DeployWords.Of`) have Deploy, Redeploy and Roll back, each that cannot run with its reason, and Deploy stands at the foot of the page.
- **Versions and branches**: each mode of the profile that takes one is offered (`DeployWords.ModesOf`). A target says to use the desktop app when its app deploys through a pipeline
  of its own, when all its modes have another fixed ref (a tag), or when they take versions only and the profile does not say how versions are tagged.

## Choosing

`DeployPage` is one screen for all three. It makes the desktop's `DeployPlan`, `RedeployPlan` or `RollBackPlan`, and has the words of Core for facts and warnings.

- **Only what was read of now is deployed on**: while the deployments or the versions are stored, outdated, being read, failed or read in part, the button
  is off with the reason.
- **"Being read" is only said while something is, or is about to be**: a choice that needs the versions reads them when they are stored, outdated or not there (`DeployPage.ReadSourcesAsync`).
- The newest version is chosen at first, as on the desktop, and a read that finds a newer one does not change the choice.
- **Where the run goes stands under the mode, before the version** (`DeployWords.Goes`), production marked: the mode decides it, not the row that was tapped.
- "Also deploys" names every other target the run reaches with what it takes the place of, or says "nothing else". **Another app's target is told like one of the
  app's own** (`DeployWords.Warnings`, `QueuedRunPlan.WarningsFor`): taken back, not to be compared, on its way already. What a pipeline does beside the profile's
  targets is not known to the app.
- What is new in the version is the approval page's (`LoadApprovalContents`), and only for a newer version over an older one.
- **Check it** is Azure DevOps' dry run (`previewRun`): it starts nothing. A no keeps the person here, with the reason.
- **A check belongs to the page it was tapped on** (`DeploymentStarts.Drop`): closing the page, or choosing something else, ends the wait for its answer. When the app
  was left or something else is open as the answer comes, nothing is asked and the page says "Check it again".
- **In a low window** its button and the words over it scroll with the rest, as the question's do (`Sizes.FieldRoom`).
- **Another team profile** closes these screens with a word (`PhoneSession.TeamReplaced`).

## A branch

What the desktop has ([Deploy from a branch](ways-to-deploy.md#deploy-from-a-branch)), through the same `DeployBranches`, for a mode with `branch`, `any` or a fixed `refs/heads/…`:

- **It goes at the commit that is shown, or not at all.** The page has the branch, its latest commit (title, short id, author, time), what runs there, what else it deploys, that a branch cannot be
  compared with that (or that this same commit runs there), and that its own pipeline file decides where the run deploys. The question has the commit and that last line too.
- `defaultBranch` is chosen at first; without one nothing is, or for `any` the newest version. **A fixed branch is shown and not chosen** (`DeployMode.OwnBranch`,
  `DeployChoice.OfModesBranch`): the phone sends its commit, the desktop as before the ref alone.
- **Another place** starts at its mode's own branch again; a version that was chosen stays. **A branch with the name of a version**, one that is known or that `versioning.tag` reads, is "branch v2.8.0"
  in the question, in Android's own and in what is said after it (`DeployWords.Called`).
- **The list** (`DeployPick.Branch`; for `any` `Source`, branches and versions under their own names) holds what the mode allows, `defaultBranch` first, then the newest commit
  (`DeployBranches.Offered`). The box finds a part of a name, a whole one first. A hundred are drawn, and a cut list says so: then a whole name that the mode allows is read by itself, 400 ms after typing pauses.
- **Only the project's own repository in Azure Repos.** For another one there is the reason and nothing to choose (the definition's `repository.url` names its project).
- **Nothing is read** before such a mode is chosen, nor while Start deployments is off. What is read is in memory while the page is open (`DeployBranchReads`).
- **Check it reads the branch again first.** One that moved, is gone or cannot be read is not checked. Its latest commit is shown and **waits for another tap**; so it does after the last look has found it.

## The question

`DeployQuestion` holds the plan that was checked; it is never built again. It says what the run puts where in place of
what, for every target and whichever app it is of, the mode and the parameters, or the run a redeploy repeats, and all warnings in one box.

- **Production's name is typed for every deployment there**, not only for an older version as on the desktop (`QueuedRunPlan.NamesAlways`), exactly, with its
  capital letters; several environments, each. One that the profile does not mark and does not say anything of counts as production: with no
  environment marked, every name is typed. Another app's target counts the same. A name that does not match says so once its field is left. The box asks for no suggestions, which some keyboards ignore, and has the keyboard learn nothing.
- **Then Android asks who it is, for every deployment**, also to test, and never before the names are right.
- Leaving the screen, the app or the project, the lock, and the switch turned off end the question.
- **In a low window** (large text, the keyboard up) its bar and its buttons scroll with the rest, so the field being written in is seen (`Sizes.FieldRoom`).

## Roll back

Everything on this page holds for it, through the same code, but for this:

- **The run is all there is to choose** (`DeploymentActionRules.RollbackRuns`), and none is chosen at first, as on the desktop. One that cannot be used (not finished, not read, its stages not known: `DeploymentActionRules.CannotRetry`) is muted there with the reason, and when none can, the menu says so.
- **There is no dry run**: Azure DevOps has none for a stage that runs again. The page and the question say so, the button is "Go on", and `DeploymentStarts.Ask` sends nothing.
- It names the run and the stage, the parameters that run had, and what is taken back: the target, those that share its stage, and as "may" those of the stages after it, which Azure DevOps may run
  again, production marked. What a later stage deploys that no target names is said not to be known, never "nothing else". What is on its way to any of them is said first (`RollBackPlan.Warnings`),
  then each target that it takes forward, as it runs a lower version itself. Android's question names every environment too, those that may be taken back after "and maybe".
- **Names** (`RollBackPlan.NamesAlways`): of every production it reaches or may reach. With a later stage
  that no target of the profile names, and no other name to type, the target's own.
- **It makes no new run.** A yes opens the run that was there, and one without an answer is over with when that stage has a newer attempt than the last look found (`StageAgain`), also
  while it only waits for an approval. After a restart too: the stage is known by its place among the run's, which never changes. A new run, or another stage of that run, is never taken for it.
- It holds up, and is held up by, the pipeline of its run.

## Between the yes and the send

**Until it has gone out, leaving stops it**: Cancel, back, the arrow and a link end the permission and the reads, and it is said that nothing was started
(`DeploymentStarts.Withdraw`). After that the button is Close, and the words say that it is being started and that closing does not stop it.

`DeploymentStarts.ConfirmAsync`, in this order; at the first that is not as it was shown nothing is sent, and the screen says what changed:

1. `DeployLastLook` in Core, as on the desktop: the project, the connection and its profile, then what runs where and what is on its way (`DeploymentReads`,
   read then and there; a part missing counts as not read), for all targets of the run. Last **the tag's commit** (`TagAsync`): a tag that is gone, names another
   commit or cannot be read stops it. For a branch **which repository the pipeline builds, then its commit** (`BranchAsync`): moved, gone, not read or not allowed stops it. Tags are matched by their whole name, as Azure DevOps finds them by how they begin. For a roll back instead **its run and that one's stages**
   ([what has to be the same](ways-to-deploy.md#rules-of-single-ways)).
2. `RunPermission` is still good: it is for this pipeline and this body (`RollBackPermission`: this run and this stage), once, for a short while, and leaving the app ends it.
3. The phone has stored that a run may be started (`UnsureChanges`): the pipeline's number, the time and for a roll back the numbers of the run, the stage's place and its attempt, no name and no version, **also with Remember the lists off**. It stays in what is stored until its answer, whatever is read meanwhile.
   When it cannot, nothing is sent.
4. `SendStep.StartRunAsync`, or `RollBackAsync`, asks for the permit of these bytes, and sends them once.

## What the guard lets out

Three lines of `PhoneWrites`. Two are `POST …/pipelines/{id}/runs`: the run, whose body has no `previewRun`, and its check, whose body has `"previewRun": true`. Each body
is a ref, for a branch always with `version`, its commit as 40 small hexadecimal digits, and the parameters as text, and nothing else: no `yamlOverride`, stages to skip, variables or other repositories, and no `version` beside a tag.
The third is `PATCH …/build/builds/{id}/stages/{stage}` with `{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}` and nothing else.
All need Start deployments and the permit. Then `ProfileRuns` works out **from the profile alone**, without the code that made the request, whether it can ask for that run:

- through Deploy's pipeline a tag in the profile's form, with one version mode's parameters and each of its parts on or off;
- through it a branch at a commit, in the form of a branch's name, that one mode allows by its patterns or always deploys, with exactly that mode's parameters and parts. Two modes that both allow it are told apart by them;
- through a target's redeploy pipeline from the ref the desktop uses, with that target's environment and the number of a run;
- the stage of a target that may be rolled back. Neither the address nor the body names its pipeline: that the run is the one that was shown is the permit's to say.

`RunGuardTests` tries to get anything else out with a permit for it.

## What becomes of it

- **A yes** opens the run, and the row shows it on its way: `StartedRuns` keeps it until the lists have it, and the deployments read asks for it by its id.
- **Another commit** in the answer than the one sent, or none, is said with it, as on the desktop (`QueuedRunPlan.CommitNote`). A run of a branch is known by its ref and its commit.
- **A no** (400 with Azure DevOps' words, 401, 403, 404, 429) says that nothing was started, on the screen where it was chosen.
- **No answer**: "It is not known whether the run was started". It is never sent again by itself, and **nothing goes through that pipeline** until the
  deployments were read whole, by a read that began after it, also after a restart. That read may come before the run does, so **a warning stays** on the choice and the
  question of that pipeline (`DeploymentStarts.MayTurnUp`), whatever is chosen or left, until such a run is seen there (this person's, of that time, and until a
  restart with the same ref and parameters) or 15 minutes have gone. **Each of several is kept by itself**, and what is seen settles one of them. A roll back's choice says it before a run is chosen.
- Going to another project and Disconnect wait for one that has gone out, as for [every write](android-writing.md).
- An approval that the run needs is asked by Azure DevOps and answered on [its own page](android-writing.md#an-answer-to-an-approval). The app approves nothing by itself.
- **In no log**: versions, tags, branches, commits, their titles and authors, names, parameters and bodies. None of a branch is stored for a deployment.

## Requests

On the fixtures: Deploy opened as the first thing 54 (what Deployments and Releases read with the switch on, and what is new), after both of them only what is due. Check it 1. The
last look 15, a sixteenth for the tag, then the run. **A branch**, once its mode is chosen: 1 for the pipeline, 1 to 10 for the
branches (3), up to 3 for their commits (1), and 1 or 2 for a chosen one whose commit the list lacks. Check it 1 more, 2 when it moved. The last look 16: the pipeline and the branch in place of the tag. A mode that takes no version reads none. Roll back opened as the first thing 32, Go on none, the last look 16 (two of them the run and its stages), then the stage.

## Assumed

Never tried against Azure DevOps: a roll back at all, and whether it runs the stages after it again ([quirks](quirks.md)); that a run with these bodies is taken with Build (Read & execute) alone, what the dry run finds, what it answers to a
person who may not queue the pipeline, that `version` beside a branch makes the run build that commit (hence the look at its answer), and that a run is in the lists a moment after it was started.
