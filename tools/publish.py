"""Include a full C0027 export and publish this checkout to the user's GitHub account."""
import argparse
import csv
import filecmp
import gzip
import json
import os
from pathlib import Path, PureWindowsPath
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
FRAME_COUNT = 52452
EXPORT_NAMES = (
    "road_ids.csv", "road_points.csv", "summary.txt", "run.json",
    "camera_heat.png", "camera_overlay.png", "map_heat.png", "map_overlay.png",
    "scheme_heat.png", "scheme_overlay.png", "calibration.json", "review.json",
    "review_riders.txt", "wind_report.json",
)
REQUIRED = ("road_ids.csv", "road_points.csv", "summary.txt", "run.json",
            "camera_heat.png", "camera_overlay.png")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def full_export(folder):
    if not all((folder / name).is_file() for name in REQUIRED):
        raise ValueError("Choose the folder made by Unity's Export PNG + CSV.")
    run = read_json(folder / "run.json")
    if PureWindowsPath(run["source"]).stem.upper() != "C0027" or run.get("status") != "completed":
        raise ValueError("This folder belongs to a different recording or an incomplete run.")
    interval = run
    if (folder / "wind_report.json").is_file():
        interval = read_json(folder / "wind_report.json")
    if interval.get("startFrame") != 0 or interval.get("frames") != FRAME_COUNT:
        raise ValueError("The chosen export covers a subclip. Select the full 52,452-frame C0027 run.")
    summary = (folder / "summary.txt").read_text(encoding="utf-8-sig")
    if summary.splitlines()[0].strip() == "DEMO":
        raise ValueError("Choose a recorded field export.")
    return "wind ON" if "Camera compensation ON" in summary else "raw coordinates"


def choose_export():
    roots = [ROOT / "unity_data", Path(r"F:\Universitet\walking-yolo-project\unity_data")]
    if os.getenv("ROADHEAT_DATA"):
        roots.insert(0, Path(os.environ["ROADHEAT_DATA"]))
    candidates = {}
    for root in roots:
        for file in root.glob("*/exports/*/run.json"):
            try:
                candidates[file.parent.resolve()] = full_export(file.parent)
            except (OSError, KeyError, ValueError, IndexError):
                continue
    ordered = sorted(candidates, key=lambda p: (candidates[p] == "wind ON", p.name), reverse=True)
    if ordered:
        for number, path in enumerate(ordered, 1):
            print(f"{number}. {candidates[path]}   {path}")
        answer = input("Full export to include [1]. Enter a number or a different folder path: ").strip()
        if not answer:
            return ordered[0]
        if answer.isdecimal() and 1 <= int(answer) <= len(ordered):
            return ordered[int(answer) - 1]
        return Path(answer.strip('"'))
    print("Choose the full Unity export containing road_ids.csv, road_points.csv and the heatmaps.")
    try:
        from tkinter import Tk, TclError, filedialog
    except ImportError:
        window = None
    else:
        try:
            window = Tk()
        except TclError:
            window = None
    if window is None:
        return Path(input("Paste the full export folder path: ").strip().strip('"'))
    window.withdraw()
    try:
        start = next((p for p in roots if p.is_dir()), Path.home())
        chosen = filedialog.askdirectory(initialdir=str(start), title="Select full RoadHeat export")
    finally:
        window.destroy()
    if not chosen:
        raise ValueError("Folder selection cancelled.")
    return Path(chosen)


def copy_export(source, results):
    source = source.expanduser().resolve()
    label = full_export(source)
    results.mkdir(parents=True, exist_ok=True)
    target = results / source.name
    if source == target.resolve():
        return target
    with tempfile.TemporaryDirectory(dir=results) as tmp:
        stage = Path(tmp) / "export"
        stage.mkdir()
        for name in EXPORT_NAMES:
            file = source / name
            if not file.is_file():
                continue
            dest = stage / name
            if name in ("run.json", "wind_report.json"):
                data = read_json(file)
                if data.get("source"):
                    data["source"] = PureWindowsPath(data["source"]).name
                dest.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
            elif name == "summary.txt":
                lines = file.read_text(encoding="utf-8-sig").splitlines()
                lines = [line for line in lines if not line.startswith("Motion file:")]
                dest.write_text("\n".join(lines) + "\n", encoding="utf-8")
            elif name.endswith(".csv") and file.stat().st_size >= 40 * 1024**2:
                dest = stage / (name + ".gz")
                with file.open("rb") as src, dest.open("wb") as stream:
                    with gzip.GzipFile(filename="", mode="wb", fileobj=stream, mtime=0) as out:
                        shutil.copyfileobj(src, out)
            else:
                shutil.copyfile(file, dest)
            if dest.stat().st_size >= 100 * 1024**2:
                raise ValueError(f"{dest.name} exceeds the GitHub single-file limit after packaging.")
        if target.exists():
            comparison = filecmp.dircmp(stage, target)
            if comparison.left_only or comparison.right_only or any(
                not filecmp.cmp(stage / n, target / n, shallow=False) for n in comparison.common_files
            ):
                raise ValueError(f"A different export already exists at {target}. Choose a fresh extraction folder.")
        else:
            stage.rename(target)
    with (target / "road_ids.csv").open(encoding="utf-8-sig", newline="") as stream:
        count = sum(1 for _ in csv.DictReader(stream))
    print(f"Included {count} on-road IDs, {FRAME_COUNT} source frames, {label}. Folder: {target}")
    return target


def command(args, *, capture=False, check=True):
    return subprocess.run(args, cwd=ROOT, check=check, text=True, encoding="utf-8",
                          errors="replace", stdout=subprocess.PIPE if capture else None,
                          stderr=subprocess.PIPE if capture else None)


def output(*args):
    return command(args, capture=True).stdout.strip()


def publish():
    for exe, package in (("git", "Git.Git"), ("gh", "GitHub.cli")):
        if not shutil.which(exe):
            raise ValueError(f"Install the missing Windows tool with: winget install --id {package} --exact\n"
                             "Then reopen Publish-RoadHeat.cmd. The selected results are saved.")
    os.environ["GH_HOST"] = "github.com"
    if command(["gh", "auth", "status", "--hostname", "github.com"], capture=True, check=False).returncode:
        command(["gh", "auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web"])
    account = json.loads(output("gh", "api", "user"))
    owner = account["login"]
    repo = f"{owner}/RoadHeat"
    url = f"https://github.com/{repo}"
    print(f"Publishing a PUBLIC project at {url}", flush=True)
    worktree = command(["git", "rev-parse", "--show-toplevel"], capture=True, check=False)
    if worktree.returncode:
        command(["git", "init", "-b", "main"])
    elif Path(worktree.stdout.strip()).resolve() != ROOT or output("git", "symbolic-ref", "--short", "HEAD") != "main":
        raise ValueError("Extract the package in its own folder outside other repositories.")
    origin = command(["git", "config", "--get", "remote.origin.url"], capture=True, check=False)
    if not origin.returncode and origin.stdout.strip().removesuffix(".git").casefold() != url.casefold():
        raise ValueError("This checkout already has a different origin. Extract a fresh copy.")
    marker = ROOT / ".git" / "roadheat-published-to"
    resumed = marker.exists() and marker.read_text(encoding="utf-8") == repo
    visible = command(["gh", "repo", "view", repo, "--json", "visibility"], capture=True, check=False)
    if not visible.returncode:
        if not resumed or json.loads(visible.stdout)["visibility"] != "PUBLIC":
            raise ValueError(f"{repo} already exists. This publisher creates a new repository. "
                             "The prepared project and full results remain in this folder.")
    command(["git", "config", "--local", "credential.https://github.com.helper", "!gh auth git-credential"])
    manifest = (ROOT / "tools" / "publish-files.txt").read_text(encoding="utf-8").splitlines()
    selected = list(dict.fromkeys(manifest + ["tools/publish-files.txt"]))
    selected += [p.relative_to(ROOT).as_posix() for p in (ROOT / "results/full").glob("*/*")
                 if p.is_file() and p.name.removesuffix(".gz") in EXPORT_NAMES]
    command(["git", "add", "--", *selected])
    unexpected = set(output("git", "-c", "core.quotepath=false", "ls-files", "-z").split("\0")) - set(selected)
    if unexpected - {""}:
        raise ValueError("This checkout contains other tracked files. Use a fresh extraction folder.")
    if command(["git", "diff", "--cached", "--quiet"], check=False).returncode == 1:
        command(["git", "-c", f"user.name={owner}", "-c",
                 f"user.email={account['id']}+{owner}@users.noreply.github.com",
                 "commit", "-m", "Publish RoadHeat project and C0027 field results"])
    if origin.returncode:
        command(["git", "remote", "add", "origin", url + ".git"])
    if visible.returncode:
        command(["gh", "repo", "create", repo, "--public", "--description",
                 "Pedestrian tracking and roadway heatmaps on Tietgensgade, Copenhagen"])
        marker.write_text(repo, encoding="utf-8")
    command(["git", "push", "--set-upstream", "origin", "main"])
    remote = output("git", "ls-remote", "--heads", "origin", "refs/heads/main").split()
    details = json.loads(output("gh", "repo", "view", repo, "--json", "visibility,url"))
    if not remote or remote[0] != output("git", "rev-parse", "HEAD") or details["visibility"] != "PUBLIC":
        raise RuntimeError("The remote commit or visibility could not be confirmed.")
    print(f"Published and verified: {details['url']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("export", nargs="?", type=Path, help="Full Unity export folder")
    parser.add_argument("--prepare-only", action="store_true", help="Copy results without contacting GitHub")
    args = parser.parse_args()
    source = args.export or choose_export()
    copy_export(source, ROOT / "results/full")
    if not args.prepare_only:
        publish()


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, IndexError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"RoadHeat: {error}", file=sys.stderr)
        sys.exit(1)
