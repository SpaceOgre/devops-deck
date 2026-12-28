A **team profile** is one file, `<name>.profile.json`, that describes how your team works in Azure DevOps:

- the organisation, project and team;
- the environments, in promotion order, and which are production;
- the release rhythm;
- the merge queue (see [The merge queue](help:merge-queue));
- the pull request defaults;
- the deploy targets (see [Deploy targets and deploying](help:deploy-targets));
- how versions are tagged.

One person writes it, and everyone on the team imports the same file. Some pages appear only once the profile has their section: Deployments with `deployments`, Releases with `versioning`, Merge queue with `mergeQueue`.

```json
{
  "name": "Fabrikam sample team",
  "organizationUrl": "https://dev.azure.com/fabrikam-sample",
  "project": "Sample Project",
  "team": "Sample Project Team",
  "environments": [ { "name": "Test" }, { "name": "Prod", "production": true } ]
}
```

Only `organizationUrl` is required. The app ignores properties it does not know, and Settings › Team profile keeps them when it saves.

## It never holds the token

The profile is shared configuration, not a secret. Your personal access token stays in the system's secret store (Windows Credential Manager, or the macOS Keychain). It is never in the profile, and the editor refuses a profile whose text contains it. Your own settings (theme, window, the pull request options) are not in the profile either. Applying a profile changes nothing in Azure DevOps.

## Importing it

**Import…** in [Settings › Team profile](place:settings-profile) reads a file:

- For the organisation you are connected to, it is applied here. If you have a profile already, you are asked before it is replaced, and can export it first. With one project, if the project and team differ, they switch to the profile's. When its project is not found or cannot be read, nothing changes, and a message says why.
- With several projects, a file for another of them than the one shown asks first, and is then applied to the project it names. Each project keeps its team, also when the file names another, and the message says so. A file for a project that is not in the app changes nothing: add the project in Settings › Connection first.
- For another organisation, it opens Connect with the organisation, project and team filled in. Only the token is left, and the profile is applied in the last step.

When you connect for the first time, the first step has it too: **Use a profile file…**. While you have changes that are not applied, Import waits: apply or discard them first.

## Editing it in Settings › Team profile

[Settings › Team profile](place:settings-profile) shows the applied profile on cards. Each row says what is set, or "Not set" and what is missing without it. Point at a text that is cut to read all of it. With no profile yet, **Start an empty profile** begins one with your organisation, project and team; nothing changes until you apply it.

With several projects, each has its own profile. Choose the project in the row at the top (or Alt+2 to Alt+5): it starts with the one your other pages show, and choosing here does not change them. Apply or discard your changes to one project before you choose another.

- **Edit…** opens a form for Environments, Versioning, Merge queue, Pull request defaults and Deployments. It checks what you type and shows a problem under the field it belongs to. For the other sections it opens the file at that section.
- **Edit as JSON** shows the whole file. It is the same draft as the forms: a change in either shows in the other.
- The **?** of a section opens its help beside the page.

While you edit, a bar at the top says what would change ("Deployments page appears · Test renamed to Staging in 6 targets"). Renaming an environment in its form renames it everywhere the profile uses it. If you leave Settings, your changes stay, unapplied.

## What each section is for

- **The profile's name** says which team's profile this is when a teammate imports it. The organisation, project and team are the connection's: Export writes them, and you change them in Settings › Connection.
- **Release rhythm** (`release`): the phase of a sprint (development, test, releasing) on home, on the Sprints page (its Backlog and Plan too), on the Releases page and where you choose a sprint to move to, how many days it counts as releasing after it ends (3 when `releasingDays` is left out), and the freeze and expected production dates on the Releases page. Without this section a sprint has no phase: a running one shows the days left until its last day, and one that is over is no longer listed on home or the Sprints page.
- **Merge queue** (`mergeQueue`): the Merge queue page, and what your team's merge queue says of each pull request (see [The merge queue](help:merge-queue)).
- **Pull request defaults** (`pullRequests`): the merge strategy Set auto-complete sends when neither the pull request nor a policy on its target branch decides it. Without this section Set auto-complete asks you how to merge, each time.
- **Environments** (`environments`): their order and colours on the Deployments and Releases pages, the environment badges of work items (with a work item field), and the stricter check before anything goes to production.
- **Deployments** (`deployments`): the Deployments page (with at least one target), Deploy, Redeploy and Roll back. With versioning, also Environments in a work item.
- **Versioning** (`versioning`): the Releases page, with each sprint's version, its tags and where each is deployed.
- **Watched repositories** and **Watched pipelines**: nothing yet. They are kept and exported for your teammates, but no page reads them in this version. The Pipelines page lists every pipeline.
- **Not read by this version**: anything else in the file, such as an older section or a later version's. It is kept, and exported as it is.

## Apply and Export

- **Apply** saves the draft with the connection. Pages appear or go at once, with no restart. It is off while the draft has problems, and the bar says how many.
- **Discard** drops the draft.
- **Export…** writes the applied profile to a file you choose, for your team to import. It never writes unapplied changes, and never the token. Comments in the file survive edits in the JSON view, but a change made in a form rewrites the file without them.

A connection imported with an older version of the app shows its profile rebuilt from what it kept, without the file's comments or watched lists. Import the file again to keep them.
