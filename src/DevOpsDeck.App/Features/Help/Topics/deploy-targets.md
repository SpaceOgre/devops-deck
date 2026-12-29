The Deployments page shows, for each app, what runs on each environment, what is on its way and what failed, and lets you deploy again from there. All of it comes from the `deployments` section of the [team profile](help:team-profile). This topic walks through that section, using the names in the example profile (`orders-api`, `web`, `search-indexer`, pipelines 50 to 54).

You edit everything below in [Settings › Team profile › Deployments](place:settings-profile-deployments), or as JSON with **Edit as JSON**. Nothing in the profile is sent to Azure DevOps.

## Environments, apps and deploy targets

- An **environment** is a place you deploy to: Test, Prod, Demo. The profile lists them in promotion order, and marks the ones that are production. The order and colours show on the Deployments and Releases pages, an environment with a work item field shows as a badge on work items, and the deploy dialogs check more strictly before production. Set them in [Settings › Team profile › Environments](place:settings-profile-environments).
- An **app** is something you deploy, such as `orders-api`. An app is just a name; the profile has no list of apps.
- A **deploy target** is one app on one environment: which pipelines deploy it, and which stage of them does the deploying. Each target is one card on the page.

```json
"environments": [
  { "name": "Test", "colour": "#E07B39" },
  { "name": "Prod", "colour": "#3FA34D", "production": true }
],
"deployments": {
  "targets": [
    { "app": "orders-api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test", "runTag": "Test" },
    { "app": "orders-api", "environment": "Prod", "pipelines": [51, 53], "stage": "deploy_prod", "runTag": "Prod" }
  ]
}
```

In Settings › Team profile › Deployments, the **Targets** tab lists the apps on the left. The app you choose shows one card per environment, holding its target or a button to add one.

## What the Deployments page shows

One line of cards per app, and one card per target. Each environment has its own column, in the profile's order, so you can compare apps straight down. An app that is not deployed to an environment leaves the place empty. A card shows:

- **What runs there now**: the newest successful deployment, with its version (`v2.7.1`), or its branch and the day it was built for a branch target (`main, 14 Dec`). Point at the card, or select it, to see the commit.
- **What is on its way**: a deployment that is running, queued or waiting for an approval (`v2.8.0 waits for you`). For a run started elsewhere the app cannot always tell where it goes: then it says `may go to Prod`. While something is deploying, a bar shows how many of the run's stages are done.
- **What did not deploy**: the last attempt, if it failed, was cancelled, or did not pass its approval or checks.

A waiting deployment can be **superseded**: something newer has replaced it or is about to, so approving it would be pointless. The card says so, and the pane on the right says by what.

Left and Right move between an app's environments, Up and Down between apps, and J and K through all of them.

When the list is too narrow for a column per environment, each target is a row with the same facts. Drag the divider to make the list wider.

Above the targets, **Waiting for you** lists the approvals waiting for you, as on home.

![The Deployments page's cards for orders-api, orders-api docs and web](deployments-page.png)

## Which runs count for a target

The app reads recent runs of the target's pipelines and looks in each run's timeline for the target's stage. A run counts when all of these hold:

1. It is a run of one of the target's `pipelines`.
2. It meets the target's `when`, if it has one (see below).
3. Its timeline has a stage named `stage` that ran. Use the YAML `stage:` name (`deploy_test`), not the stage's display name.

The **run tag** (`runTag`) only helps find runs: the app asks Azure DevOps for the runs that carry that tag, which is quicker than reading every run. It is not a condition. A run that waits for approval at a stage has no tag yet, because a job inside the stage puts it there. Leave the run tag out and the app reads the pipelines' latest runs instead. **Runs to read** (`runs`, 10 when left out) says how many.

**A stage that succeeded counts as deployed**, also when its deploy job was skipped inside it: the app looks at the stage, not at its jobs. If your pipeline skips the job for some runs (a run for another app, or a run without a deploy), say which runs do deploy with `when` (below). Otherwise the page says that such a run is what runs there.

**What runs now is remembered.** When later runs push it out of the runs read, the app still reads that one run by itself until a newer deployment succeeds. When no deployment is found at all, the page says **not known**: something may well run there, further back than the app reads.

`source` says what the target deploys: `tag` (the default) for an environment that gets version tags, or `branch` for one that runs a branch, such as web's Test. The Releases page only uses tag targets.

### Conditions: `when`, and "or"

When one pipeline deploys several things, `when` says which runs deployed this target. It names pipeline parameters and the value a run must have had:

```json
{ "app": "orders-api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test",
  "when": { "deployApi": "true" } }
```

A run counts only if every parameter in the map matches. Use a list of maps for "or": a run counts if any one map matches, in full.

```json
{ "app": "orders-api docs", "environment": "Test", "pipelines": [51], "stage": "deploy_test",
  "when": [ { "includeDocs": "true" }, { "environment": "Docs" } ] }
```

In the form, a target without conditions says "Counts every run of the stage." Click **Add a condition** to add one. Each group of conditions sits under "Counts a run when"; **Or when…** adds another group.

## Parameter defaults, and why they are needed

A run only records the parameters it was queued with. If someone queues orders-api Deploy without touching `deployApi`, the run does not say `deployApi: true`, even though the pipeline used its default. The app cannot read a YAML pipeline's defaults, so you tell it:

```json
"parameterDefaults": { "deployApi": "true", "deployWeb": "true", "includeDocs": "false" }
```

A parameter a run left out then counts as this value in `when`. If a pipeline leaves a parameter out with another meaning, give that pipeline its own values; the shared map still covers the rest:

```json
"pipelineParameterDefaults": [ { "pipeline": 53, "parameters": { "deployWeb": "false" } } ]
```

Without defaults, a run that left the parameter out meets no condition on it, so it does not count.

In the form, **Parameter defaults** sit under the target cards. **Other values for one pipeline…** adds a block for a single pipeline.

## Deploy

Deploy queues the profile's deploy pipeline (`deploy.pipeline`) for a version, or for a branch where the mode allows it. Open it from a target's **Deploy…** button, or from the palette ("Deploy target: deploy…"). It has no key, so one stray key cannot start a deploy. It is offered only when the deploy pipeline is one of the target's pipelines and a mode deploys to the target's environment.

### Modes

A **mode** is one way of running the deploy pipeline: the parameters it sends and the environments it deploys to, in order.

```json
"deploy": {
  "pipeline": 51,
  "modes": [
    { "name": "Release", "ref": "tag", "parameters": { "environment": "Release" }, "environments": ["Test", "Prod", "Demo"] },
    { "name": "Hotfix", "ref": "tag", "parameters": { "environment": "Hotfix" }, "environments": ["Prod", "Demo"] }
  ]
}
```

**What it deploys** (`ref`) says what you may choose in the dialog:

- **A version** (`"tag"`): only version tags. Use it for releases.
- **A branch** (`"branch"`): only the branches you allow.
- **A version or a branch** (`"any"`): both, in two groups.
- **Always the same branch** (a full `refs/...` name): nothing to choose. In the form you may type just `main`; it becomes `refs/heads/main` when you leave the field.

The form warns when a mode sends exactly the same parameters as another that deploys to an environment this one does not list: the pipeline may deploy there too. A mode without `environments` deploys to every environment, production included. The dialog offers the modes that deploy to the target's environment, and picks the first.

### Deploy a branch

A mode that offers branches lists them in `branches`. `*` stands for any text, and capitals count. Avoid `*` alone: it allows every branch, and the profile form warns. `defaultBranch` is the one suggested first:

```json
{ "name": "Trial", "ref": "branch", "branches": ["main", "release/*", "feature/*"], "defaultBranch": "main",
  "parameters": { "environment": "Trial" }, "environments": ["Test"] }
```

Type a part of the name in the dialog and pick the branch. The dialog then shows its latest commit, and that commit is what is deployed. If the branch moves after the dry run, nothing is sent, and you start Deploy again. A branch has no version, so the app cannot say whether it is older than what runs now. For production it therefore always asks you to type the environment's name, and the profile form warns when such a mode reaches production.

The run uses the branch's own pipeline file, so the stages in that branch decide where it deploys, not the mode's `environments`. A branch that adds a production stage would reach production from a mode meant for Test, without the name being asked for. Guard against that in Azure DevOps: put a branch check ("Branch control") on the production environment, so only the branches and tags you name can deploy there. Keep the patterns in `branches` narrow too.

Everyone who imports the profile needs an app version that knows branches: an older one refuses the profile.

### Parts

**Parts** are checkboxes for the pipeline's switches, each sent as `"true"` or `"false"`:

```json
"parts": [
  { "parameter": "deployApi", "label": "API" },
  { "parameter": "deployWeb", "label": "Web" },
  { "parameter": "includeDocs", "label": "Docs site", "default": false }
]
```

A mode can have its own parts instead (`"parts"` inside the mode; `[]` means none). When you change the mode, a box you ticked or unticked keeps your choice. Boxes you left alone start as the new mode says.

A box starts ticked as the target's `when` says, else as the part's `default`, else ticked. The dialog says so if the run as chosen would not count for the target. With nothing ticked, the dialog asks you to tick at least one part.

### What is sent

The dialog lists every environment the mode deploys to, in promotion order. For each, it shows what runs there now and what replaces it ("Prod (production): v2.7.1 (run 9119) → v2.8.0"). It also says that each stage's own checks and approvals still apply. Azure DevOps records the run as yours, the owner of the token.

The run is queued at the chosen ref with the mode's parameters, then each part not already named. A parameter the profile does not name is never sent.

![The Deploy dialog for orders-api on Test after its dry run](deploy-dialog.png)

### An app with its own pipeline

Some apps are deployed by a pipeline of their own rather than the shared one. List them in `appDeploys`:

```json
"appDeploys": [ { "app": "search-indexer", "pipeline": 54 } ]
```

Deploy then queues that pipeline **as it is**: no ref and no parameters, so Azure DevOps runs its default branch. The dialog has no mode, version or parts. Without `environments` the entry covers every environment the app has a target on. Redeploy is offered for the app only when the entry has a `redeploy` of its own.

In the form, choose the app on the Targets tab and set **Deployed with** to "Its own pipeline, queued as it is".

## Redeploy and Roll back

They sound alike but do different things:

- **Redeploy** queues the redeploy pipeline (`redeploy.pipeline`) to put an earlier run's build on one environment again. It sends the environment (`environmentParameter`), the run whose artifacts to use (`sourceRunParameter`), and its parts. It is queued on the main branch. You pick the source from the target's history (the current one is picked first). Choosing anything but the newest one is treated as going back.
- **Roll back** reruns the target's stage of an earlier, finished run, with all its jobs and that run's artifacts. Nothing is rebuilt, and database migrations are not undone. Azure DevOps may run the stages after it again; the dialog names them. The stage's approval is asked again. It is refused for a target with `"rollback": false`, and for one whose stage another target shares unless it says `"rollback": true`. It is also refused when nothing earlier succeeded there.

```json
"redeploy": { "pipeline": 53, "environmentParameter": "environment", "sourceRunParameter": "redeployOf",
  "parts": [ { "parameter": "deployApi", "label": "API", "default": true } ] }
```

## What keeps it safe

- **The dry run.** Deploy and Redeploy first send a dry run with **Check (dry run)**: Azure DevOps checks exactly what the Deploy or Redeploy button would send and creates no run. **That button stays off until the dry run passes**, and goes off again when you change any choice afterwards, so you check again. If Azure DevOps refuses the dry run, its message is shown and nothing else is sent. Roll back has no dry run (Azure DevOps has none for a stage retry), and its dialog says so.
- **Production.** A dialog counts as production when an environment it deploys to is production. Deploy counts when any of its mode's environments is, so a Release deploy started from Test counts. In a production dialog, **Enter never confirms**: use Space or a click on the button that sends.
- **Typing the name.** Roll back on production asks you to type the environment's name exactly (`Prod`), also when only a later stage of the run deploys there, or when the app cannot tell which stages come after it. So does a Deploy or Redeploy of a version older than what a production environment runs, every Deploy of a branch you chose to production, and a Deploy or Redeploy that cannot be compared with what production runs now: something without a version (a branch or a commit), or **not known**. A mode that always deploys the same branch, and an app's own pipeline, ask only when what runs there is not known. When it is not known, every Deploy to production takes the name, also one with nothing to choose. **not known** also shows when the app was closed so long that it could not read every run since. Two production environments mean both names, as the box shows them (`Prod-EU and Prod-US`).
- **The other ways.** Rerunning a failed deploy run, and approving a deployment, put that run's version on the environment. Their dialogs say what runs there now, and an older version onto production, or one that cannot be compared with it, needs the name typed too. Two versions are compared by their numbers. Without them, only the same commit of the same branch counts as not older: a run can be started on an older commit, so the newest run need not have the newest code. If what runs there could not be read, a rerun asks for the stage's name, and an approval waits until it is read. Both ask for the stage's name when none of your targets fits the stage. Both also warn when the run is of a branch or tag that no mode allows for that environment: someone started it outside the app. Creating a tag that starts a deploy to production asks for the environment's name too, when it may be older than what runs there. Queuing a pull request's check again asks for the production environment's name when the check's pipeline has a stage that deploys there.
- **Checked again when you confirm.** The app compares with what runs there, and what is on its way there, once more just before it sends: for production it reads that right then, elsewhere it may be up to a minute old. A branch you chose is read again last. If anything changed while the dialog was open, or cannot be read, nothing is sent and it says why.
- **What it cannot see.** Someone can roll back outside the app, to a run so old that it is no longer among the latest ones the app reads. If that happens while the app is not reading (closed, or on another page), the app does not see it: the page still shows the version from before the rollback. If you know of such a rollback, look in Azure DevOps before you deploy.
- **Mark production.** All of this depends on an environment marked as production in the profile. Without one the Deployments page and Settings › Team profile say so.
- Every dialog starts on its first choice, never on the button that sends, and Esc cancels.

## The first time

1. In [Settings › Team profile › Environments](place:settings-profile-environments), list your environments in promotion order and mark production.
2. Open [Settings › Team profile › Deployments](place:settings-profile-deployments) and turn it on. Click **Add an app**, name it, and fill in its first target: the pipelines, the stage's identifier (the list offers the stages seen in runs once the Deployments page has read them) and, if the stage tags its runs, the run tag.
3. On the other environments' cards, choose **Copy from Test** and click **Add the target**: the environment's name is replaced in the stage and run tag (`deploy_test` becomes `deploy_prod`).
4. If one pipeline deploys several apps, add conditions (`when`), and add parameter defaults for the switches a run can leave out.
5. Click **Apply** in the bar at the top. The Deployments page appears on the rail. Check each card against what you know runs there.
6. To deploy from the app, turn on **Deploy** on the Deploy tab: its pipeline, one mode per way you run it, and its parts. Add **Redeploy** if you have such a pipeline. Click **Apply** again.
7. Try Deploy on a Test target and press **Check (dry run)** before anything else.
8. Click **Export…** in the summary and share the file, so your team imports the same profile.
