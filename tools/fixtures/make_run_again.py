"""Writes fixtures/run-again: the default set where a deploy stage was run again.

v2.7.1's stage for Prod (run 9119) was run a second time and failed. Azure DevOps names the attempt before it, but has its
timeline no longer, so what runs on Prod is not known: v2.7.1 may have been deployed there the first time. The files are the
same on every run. Run from the repository root:

    python tools/fixtures/make_run_again.py
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFAULT = ROOT / "fixtures" / "default" / "deployments"
OUT = ROOT / "fixtures" / "run-again"
TIMELINE = "Sample Project/_apis/build/builds/9119/timeline"
EARLIER = "5a3c1e00-0000-4000-8000-0000000ea119"


def write(name: str, value) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / name).write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def main() -> None:
    timeline = json.loads((DEFAULT / "timeline-9119.json").read_text(encoding="utf-8"))
    stage = next(r for r in timeline["records"] if r["identifier"] == "deploy_prod")
    stage |= {
        "attempt": 2,
        "result": "failed",
        "startTime": "2026-12-14T08:40:00Z",
        "finishTime": "2026-12-14T08:52:00Z",
        "previousAttempts": [{"attempt": 1, "timelineId": EARLIER, "recordId": "5a3c1e00-0000-4000-8000-00d9119a0003"}],
    }
    write("timeline-9119.json", timeline)
    write("timeline-gone.json", {"message": "The timeline was not found.", "typeKey": "TimelineNotFoundException"})
    write("manifest.json", {"basedOn": "../default", "responses": [
        {"path": TIMELINE, "file": "timeline-9119.json"},
        {"path": f"{TIMELINE}/{EARLIER}", "file": "timeline-gone.json", "status": 404},
    ]})


if __name__ == "__main__":
    main()
