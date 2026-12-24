"""Writes fixtures/five-environments: the other team (fixtures/other-team) with a profile that names five environments.

The Deployments page shows a column per environment, however many a team has and however long their names are. Based on
the other team's set, with its files, plus: a profile with five environments and four apps (all five of them, two, one, and one
that was never deployed), the runs of three more pipelines and their timelines. One run is on its way, one failed, one was built from a branch with
a long name, and one waits for approval (the other team's own).

The files are the same on every run. Run from the repository root, after make_other_team.py:

    python tools/fixtures/make_five_environments.py
"""

import shutil

import make_other_team as team

OUT = team.ROOT / "fixtures" / "five-environments"
ENVIRONMENTS = [("Shared sandbox", "#7A6FF0"), ("Integration testing", "#E07B39"), ("Acceptance for partners", "#C2549D"), ("Staging", "#2BA39A"), ("Live", "#3FA34D")]
STAGES = ["Compile"] + [name for name, _ in ENVIRONMENTS]
GATEWAY, STATEMENTS, ARCHIVE = 63, 64, 65


def target(app: str, pipeline: int, environment: str) -> dict:
    return {"app": app, "environment": environment, "pipelines": [pipeline], "stage": environment.lower().replace(" ", "_"), "source": "branch"}


def stages(done: int, last=None, message=None) -> list:
    """The first `done` stages succeeded, the next one is `last` (running or failed), the others never started."""
    result = [(name, "completed", "succeeded", None) for name in STAGES[:done]]
    if last == "running":
        result.append((STAGES[done], "inProgress", None, None))
        result += [(name, "pending", None, None) for name in STAGES[done + 1:]]
    elif last == "failed":
        result.append((STAGES[done], "completed", "failed", message))
        result += [(name, "completed", "skipped", None) for name in STAGES[done + 1:]]
    return result


def timeline(run: dict, of_run: list) -> dict:
    """The other team's timeline, on the run's own day: its ages differ."""
    day = run["queueTime"][:11]
    result = team.timeline(run["id"], of_run)
    for record in result["records"]:
        for time in ("startTime", "finishTime"):
            if record.get(time):
                record[time] = day + run["queueTime"][11:14] + record[time][14:]
    return result


def main() -> None:
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    team.OUT = OUT
    team.responses.clear()
    team.DEFINITIONS.update({GATEWAY: "payments-gateway ship", STATEMENTS: "customer-statements ship", ARCHIVE: "archive-viewer ship"})
    runs = [
        (team.run(6303, GATEWAY, "2026.50.3", "inProgress", None, team.IVO, "main", "2026-12-14T08:50:00Z"), stages(2, "running")),
        (team.run(6302, GATEWAY, "2026.50.2", "completed", "failed", team.NOOR, "main", "2026-12-13T15:10:00Z", "2026-12-13T15:42:00Z"),
         stages(3, "failed", "The partner's test host did not answer.")),
        (team.run(6301, GATEWAY, "2026.50.1", "completed", "succeeded", team.NOOR, "release/2026-week-50-payments-by-reference", "2026-12-10T09:00:00Z", "2026-12-10T10:05:00Z"),
         stages(6)),
        (team.run(6401, STATEMENTS, "2026.49.1", "completed", "succeeded", team.ROBIN, "main", "2026-12-04T13:00:00Z", "2026-12-04T13:20:00Z"),
         [("Compile", "completed", "succeeded", None), ("Acceptance for partners", "completed", "succeeded", None)]),
    ]
    builds = f"{team.PROJECT}/_apis/build/builds"
    of = {pipeline: [r for r, _ in runs if r["definition"]["id"] == pipeline] for pipeline in (GATEWAY, STATEMENTS, ARCHIVE)}
    for pipeline, listed in of.items():
        team.answer(builds, team.write(f"runs-of-{pipeline}.json", team.listed(listed)), query=f"definitions={pipeline}&queryOrder=queueTimeDescending")
    waiting = next(r for r in team.RUNS if r["id"] == 6203)
    unfinished = [r for r, _ in runs if r["status"] != "completed"] + [waiting]
    team.answer(builds, team.write("runs-unfinished.json", team.listed(unfinished)),
                query=f"definitions=62,{GATEWAY},{STATEMENTS},{ARCHIVE}&queryOrder=queueTimeDescending")
    for r, of_run in runs:
        team.answer(builds, team.write(f"runs-{r['id']}.json", team.listed([r])), query=f"buildIds={r['id']}")
        team.answer(f"{builds}/{r['id']}/timeline", team.write(f"timeline-{r['id']}.json", timeline(r, of_run)))
    team.write("manifest.json", {
        "basedOn": "../other-team",
        "connection": {
            "organizationUrl": team.ORG, "project": team.PROJECT, "projectId": team.PROJECT_ID, "team": team.TEAM, "teamId": team.TEAM_ID,
            "signedInAs": team.ALEX["displayName"],
            "environments": [{"name": name, "colour": colour, **({"production": True} if name == "Live" else {})} for name, colour in ENVIRONMENTS],
            "deployments": {"targets": [
                *[target("payments-gateway", GATEWAY, name) for name, _ in ENVIRONMENTS],
                target("ledger-service", 62, "Staging"), target("ledger-service", 62, "Live"),
                target("customer-statements-and-reminders", STATEMENTS, "Acceptance for partners"),
                target("archive-viewer", ARCHIVE, "Live"),
            ]},
        },
        "responses": team.responses})
    print(f"Wrote {OUT.relative_to(team.ROOT).as_posix()}: {len(team.responses)} answers.")


if __name__ == "__main__":
    main()
