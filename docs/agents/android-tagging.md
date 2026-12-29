# Tagging a version from the phone

**Tag…** on the next version in Releases: one new tag, on the newest commit of that version's branch. Read [Writing on the phone](android-writing.md) and
[Deploying from the phone](android-deploying.md) first: the locks, the send step, the fingerprint and what a pipeline may start are theirs. The rules of a
tag are the desktop's, from Core: [Creating a tag](tags.md).

## When it is there

- Behind the same switch as a deployment, **Start deployments**, and it needs **Code (Read & write)**, not Build. The switch is also there for a
  project that has versions and no deploy targets. **Each of the two says its own scope, and only what the profile has is named** (`StartNeeds`): in Settings, for a new token and in the token check.
- The [token check](android-token-check.md) names that scope while the switch is on. **A token without it keeps Deploy working**: a refused tag says what is missing, and so does
  the question from then on until one goes through (`TagPage.Missing`). It is said, not closed: the token may have been given the scope since.
- On a row of Releases that is next (`ReleasesPage.CanTag`), in the place of its environments, where it cannot be yet. Not on one whose version before it is not tagged either.
- **A commit that has a version tag is nothing to tag** (`TagPlan.VersionOn`), stricter than the desktop: right after a tag its branch has nothing new, and the row says "no new commits since v2.8.1" in place of the button. For
  that Releases reads the branches while the switch is on; when it cannot, the button is there and the question finds out. Redeploy runs a version again.
- **Nothing is chosen**: the name is the profile's form with the version that comes next (`VersionTagChoices`), the repository is the profile's, the commit is the
  newest of the version's branch. No message, no other name, no other commit or branch: the desktop has those.

## The question

`TagPage` reads all of it when it is opened, so the screen is the question at once. `TagPlan` holds what was read, and `TagQuestion` says the name, the repository, the branch, the commit with its title,
author, time and build, what the tag starts and where that may deploy it (`TagEffects`, the desktop's words), the warnings, and **that the app cannot take a tag back**.

- **Nothing to create** is said as a sentence: a tag of that name in any letters, another version next by now, a commit that has a version already, no such branch, a commit that is not told, what runs there not
  read, or more tags than are read, as a higher one may be among the rest. Where reading it again would ask for the same name (`TagLook.Not`, `IsOver`), the button goes **back to Releases**, which is read again.
- A build that failed, runs or was cancelled is a warning, and so is one **not found or not read**, with the reason.
- Production is marked in the list of where it may go, as in the other questions (`DeployWords.MarkOf`).
- **Names are typed for every environment that is production, or may be, and that the tag may deploy to** (`TagPlan.NamesOf`), also for a newer version, which the desktop does not
  ask for. With what it starts not known those are the targets that deploy tags, and every production of the profile besides. **When the profile marks none, every environment counts**, in both.
- No name only where [three earlier tags started nothing](tags.md#when-no-name-is-typed), which the question says. The fingerprint is asked for all the same.
- It is not in the saved screens: after a restart the person is back at Releases.

## Between the yes and the send

`VersionTags.ConfirmAsync`. Until it has gone out, Cancel, back, a link, leaving the app, the lock, the switch, another team profile and another project end it, and it is said that nothing was created. In this order:

1. The connection and its profile are the same, and **`TagPlan` is read once more** and compared with the one that was shown (`TagPlan.ChangeTo`): that the tag is not there and still next, the
   branch's newest commit, its words, its build, what it starts, what runs where, the warnings and the names. A failed read sends nothing. At the first difference nothing goes, the screen says what changed, and
   **what is there now is a new question**, with its names to type again.
2. `TagPermission` is still good: this repository, name and commit, once, for a short while.
3. The phone has stored that a tag may be created (`UnsureChanges`): the time and nothing else, also with Remember the lists off. When it cannot, nothing is sent.
4. **The branch's newest commit and the tags are read once more** (`TagPlan.LastChangeAsync`), the very last before the send: in the look they are the first of many reads. Another tip, another next version, or a failed read sends nothing.
5. `SendStep.CreateTagAsync` asks for the permit of these bytes, and sends them once.

## What the guard lets out

One line of `PhoneWrites`: `POST …/git/repositories/{name}/refs`. That address also moves and deletes, and does so for branches, so **the body is what is checked**: an array of exactly one entry with
`name`, `oldObjectId` and `newObjectId` and nothing else; the name `refs/tags/` and a name git allows; the old id forty zeros, so it can only be new; the new id a whole commit id and not zeros,
which would delete. Then `ProfileRuns`, from the profile alone: its versioning's repository, by that name, and a version in its form written as the app writes it. The commit is the
permit's to know. `RunGuardTests` tries everything else with a permit for it.

## What becomes of it

- **Yes** only when the answer says so of this name and this commit: Azure DevOps answers a refusal with a 200 too, and that is said in the desktop's words (`TagWords`).
- **No**: "Nothing was created", with the reason, at the question. A person who may not create tags is told that, and it says nothing about the token.
- **No answer**, or one that does not say: "It is not known whether the tag was created". It is never sent again by itself, and what was read before it cannot be confirmed any more: the screen has "Read again" for that, as it cannot be pulled down. Each read of the tags since looks for it (`VersionTags.Seen`): there on
  that commit is said, and **there on another commit is said as that**: somebody else may have made it. Until then, or for 15 minutes, each question says that it may still turn up. A second try cannot do harm: the same name is refused.
- **What is out is in everything that is stored until its answer** (`VersionTags.Store`): news of an earlier one does not take its place. `DeploymentStarts` does the same.
- After a restart only the time is known, so it says "a tag".
- Going to another project and Disconnect wait for one that has gone out, as for [every write](android-writing.md).
- **In no log**: names, versions, commits, branches and bodies.

## Requests

On the fixtures, after Releases: the question 19 (the tags, the branches, the commits, the runs of the branch and of the earlier tag, and what runs where), the last look the same 19, the branch and the tags once more, 2, then the tag. While the switch is on Releases takes 1 more, for the branches. When it was created the versions and the deployments are read again.

## Assumed

Never tried against Azure DevOps: that Code (Read & write) alone is enough to create a tag without a message, what it answers to a token without that scope and to a person without "Create tag", and that
the tag is in the lists a moment after its yes. What the desktop rests on is in [quirks](quirks.md).
