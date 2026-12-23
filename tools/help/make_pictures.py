"""Regenerates the help topics' pictures (src/DevOpsDeck.App/Features/Help/Pictures/) from the app in fixture mode.

Each picture is the app's own --screenshot of fixtures/default at 1440 x 900 in the dark theme, cropped to the part a
topic talks about and saved as a 256-colour PNG to keep it small. Nothing else is read: no desktop, no network, no real
organisation. Run from the repository root, after building or publishing the app:

    python tools/help/make_pictures.py publish/win-x64/DevOpsDeck.exe

The full screenshots go to artifacts/screenshots/ (ignored by git); only the crops are committed. A crop box is in the
1440 x 900 window's pixels: after a layout change, look at the full screenshot and move the box (docs/agents/help.md).
"""

import subprocess
import sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
PICTURES = ROOT / "src" / "DevOpsDeck.App" / "Features" / "Help" / "Pictures"
SCREENSHOTS = ROOT / "artifacts" / "screenshots"

# name: (the app's arguments after --fixtures, the crop box (left, top, right, bottom))
SHOTS = {
    # The Deployments page's targets, from orders-api to search-indexer (deploy-targets.md, "What the Deployments page shows").
    "deployments-page.png": (
        ["--view", "deployments", "--action", "select-target:orders-api/Test"],
        (49, 216, 607, 640),
    ),
    # Deploy on orders-api/Test after its dry run (deploy-targets.md, "What is sent").
    "deploy-dialog.png": (
        ["--view", "deployments", "--action", "select-target:orders-api/Test,deploy,check"],
        (421, 97, 1019, 786),
    ),
}


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2

    exe = Path(sys.argv[1]).resolve()
    PICTURES.mkdir(parents=True, exist_ok=True)
    SCREENSHOTS.mkdir(parents=True, exist_ok=True)
    for name, (arguments, box) in SHOTS.items():
        full = SCREENSHOTS / ("help-full-" + name)
        command = [str(exe), "--fixtures", "fixtures/default", *arguments, "--theme", "dark", "--screenshot", str(full)]
        subprocess.run(command, cwd=ROOT, check=True, timeout=180)
        with Image.open(full) as image:
            if image.size != (1440, 900):
                raise SystemExit(f"{full} is {image.size}, not 1440 x 900: the crop boxes assume the default window.")
            picture = image.convert("RGB").crop(box).quantize(colors=256, method=Image.Quantize.MEDIANCUT)
            picture.save(PICTURES / name, optimize=True)
        print(f"{name}: {box[2] - box[0]} x {box[3] - box[1]}, {(PICTURES / name).stat().st_size} bytes")

    return 0


if __name__ == "__main__":
    sys.exit(main())
