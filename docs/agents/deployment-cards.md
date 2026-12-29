# Deployment cards

The [Deployments page](deployments-releases.md#deployments-page) shows each deploy target as a card when they fit.

`DeploymentCardView` in an `EnvironmentColumnsPanel`; its words are `DeploymentCard` (in [Core](core.md), so the phone app says the same), made of
`DeploymentPresenter`'s, which the rows and the pane use too.

- **Columns**: every environment that has a target, in the profile's order, the same for every app and also while a filter
  hides targets (`DeploymentCard.Columns`); an app without an environment leaves its place empty.
- **Cards or rows**: cards when the list pane holds `Size.EnvironmentCard.Min` per column (`DeploymentsView.CardsFrom`, in
  `LayoutWidths.Named`), however many there are; three fit the default list. The view tells the panel (`ShowsCards`). The
  selection, the filter, the menu and the keyboard's place are the same in both.
- **What a card says**: the environment, the state's icon (the row's), what runs there, since when and the part note. A build
  without a version is its branch and the day it was built (`main, 14 Dec`), when that run was read (`Deployment.BuiltAt`; a
  redeploy's is the run it deployed again) and no other build on the card would read the same; else branch and commit, as
  in the pane. The tooltip is the row's and has the commits.
- **Under the rule**, only when there is something: first what is on its way, with its part note (what runs, else what waits
  for me, then for others, else what is queued); the last attempt that did not deploy, which comes before something only
  queued unless it was a decision (rejected, cancelled); then how many more, my approvals first and in the waiting tone
  ("1 more waits for you"); last the runs that could not be read. So a failure or a rejection never hides what still runs or
  waits. Whose approval it is comes from the two groups above (`DeploymentTargetPanel.WaitsFor`); in neither, it "waits for
  approval". The card's edge is the waiting one whenever anything there waits.
- **One that still waits after a newer one was deployed** is never the next step: with nothing else on its way it says "older,
  superseded by v2.8.0" (without versions only "superseded by …", `DeploymentPresenter.OlderNote`), else it is counted as "1
  superseded waits for you".
- **Not known is said**: "not known" with "1 run could not be read", "not read yet" (a list stored by an older version),
  "v2.7.1 ran there before", "since v2.7.1 was run again" (or its run could not be read; [why](ways-to-deploy.md#a-stage-that-was-run-again)), or "no deployment among the runs read"; never "not deployed".
- **The bar** is the share of the running run's stages that are over (`RunStagesDone` of `RunStages`), said in its tooltip;
  without a running deployment there is none.
- **The app's word** beside its name (`DeploymentCard.Doing`): where it deploys, else how many environments wait, else where
  the last attempt failed (a rejection or a cancellation is not said there), else where one is queued. While it deploys, how
  many wait stands beside it when it fits (`AlsoWaits`).
- **The filter** searches the card's text too, in both forms.
- **The first choice** (nothing picked) stays until it is gone, also when the form or the order changes.
- **Keys** (`IPanePage.FoldSelection` and `MoveLine`): Left and Right go to the app's card beside, Up and Down to the same column of the next app, or its nearest card
  (the column is remembered until any other key or a click chooses a card), and from the first app up to the approvals; j and k walk every
  card. With an approval selected Left and Right still close and open "Waiting for others".

`DeploymentCardTests` has the words and the keys, `DeploymentCardsWindowTests` the columns, the width, the keyboard and the
layout at every card width. No request is sent for the cards.
