"""Export unfiltered tracks from the Windows walking-yolo environment for RoadHeat.

The default test reads 01:00 to 01:30. --start 0 --duration 0 reads the whole source.
No annotated video is required. All road decisions and heatmap rendering run in Unity.
"""
import argparse
import csv
import json
import math
import os
import sys
import time
from datetime import datetime
from pathlib import Path


def seconds(value):
    n = float(value)
    if not math.isfinite(n) or n < 0:
        raise argparse.ArgumentTypeError("Use seconds >= 0")
    return n


def as_local(root, value):
    p = Path(value).expanduser()
    return (p if p.is_absolute() else root / p).resolve()


def ride_vote(person, vehicles):
    """Evidence for review, not a rider classifier. Require a vehicle at leg height."""
    l, t, r, b = person[:4]
    h, w, mid = b-t, r-l, (l+r)*0.5
    if min(h, w) <= 0:
        return 0
    for vl, vt, vr, vb, score, kind in vehicles:
        if int(kind) not in (1, 3) or score < 0.35:
            continue
        if (vl <= mid <= vr and 0.28*h < vb-vt < 1.15*h
                and t+0.29*h <= vt <= t+0.85*h and b-0.13*h <= vb <= b+0.46*h
                and min(vr, r)-max(vl, l) > 0.45*w and vr-vl >= 0.55*w):
            return 1
    return 0


def rows(result):
    if result.boxes is None:
        return ()
    return result.boxes.data.detach().cpu().numpy()


def export(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("video", nargs="?", default=r"F:\Universitet\C0027.MP4")
    parser.add_argument("--project", default=r"F:\Universitet\walking-yolo-project")
    parser.add_argument("--start", type=seconds, default=60)
    parser.add_argument("--duration", type=seconds, default=30, help="0 = to the end of the source")
    parser.add_argument("--imgsz", type=int, default=1280)
    parser.add_argument("--no-rider-check", action="store_true", help="Skip the optional vehicle observations.")
    args = parser.parse_args(argv)
    project = Path(args.project).expanduser().resolve()
    source = as_local(project, args.video)
    weights, original = project / "yolo26n.pt", project / "custom_tracker.yaml"
    if args.imgsz < 32 or args.imgsz % 32:
        parser.error("--imgsz must be a positive multiple of 32")
    for path in (source, weights, original):
        if not path.is_file():
            parser.error(f"Missing file: {path}")
    import cv2
    import torch
    import yaml
    from ultralytics import YOLO

    config = yaml.safe_load(original.read_text(encoding="utf-8-sig"))
    if config.get("tracker_type") != "tracktrack":
        parser.error("Expected the walking-yolo TrackTrack configuration.")
    config.update(track_high_thresh=0.25, track_low_thresh=0.1, new_track_thresh=0.35)
    verify_ort = False
    if config.get("with_reid") and config.get("model") not in (None, "auto"):
        reid = as_local(project, config["model"])
        if not reid.is_file():
            parser.error(f"Missing ReID model: {reid}")
        config["model"] = str(reid)
        if reid.suffix.lower() == ".onnx":
            import onnxruntime as ort
            ort.preload_dlls()
            verify_ort = True
    if not torch.cuda.is_available():
        parser.error(r'CUDA unavailable. Use conda activate "F:\CondaEnvs\walking-yolo"')
    torch.ones(1, device="cuda:0").sum().item()
    os.chdir(project)
    cap = cv2.VideoCapture(str(source))
    out = None
    completed = 0
    status = "failed"
    started = time.monotonic()
    meta = {}
    try:
        fps = cap.get(cv2.CAP_PROP_FPS)
        if not cap.isOpened() or not math.isfinite(fps) or fps <= 0:
            raise RuntimeError("Could not read the source video or FPS.")
        count = cap.get(cv2.CAP_PROP_FRAME_COUNT)
        if not math.isfinite(count) or count <= 0:
            raise RuntimeError("Frame count unavailable. Use the original local MP4.")
        total, first = int(round(count)), int(round(args.start*fps))
        if first >= total:
            raise ValueError("Start time is beyond the end of this recording.")
        target = min(total-first, max(1, round(args.duration*fps))) if args.duration else total-first
        if first:
            if not cap.set(cv2.CAP_PROP_POS_FRAMES, first) or abs(cap.get(cv2.CAP_PROP_POS_FRAMES)-first) > .5:
                raise RuntimeError("Cannot seek accurately to the start of this segment.")
        root = project / "unity_data"
        out = root / (source.stem + datetime.now().strftime("_%Y%m%d_%H%M%S_%f"))
        out.mkdir(parents=True)
        tracker = out / "tracker.yaml"
        tracker.write_text(yaml.safe_dump(config, sort_keys=False), encoding="utf-8")
        # A stable key allows the short test and full run to share the same manual calibration.
        import hashlib
        key = hashlib.sha256(f"{source}|{source.stat().st_size}|{source.stat().st_mtime_ns}".encode()).hexdigest()[:16]
        meta = dict(source=str(source), cameraKey=key, fps=float(fps), startFrame=first,
                    framesPlanned=target, sourceFrames=total, imgsz=args.imgsz,
                    riderCheck=not args.no_rider_check, model=str(weights), schema=1)
        print(f"GPU: {torch.cuda.get_device_name(0)} | {first/fps:.2f} s to {(first+target)/fps:.2f} s | {target} frames")
        print(f"Dataset: {out}", flush=True)
        model = YOLO(str(weights))
        # Keep vehicle inference independent of TrackTrack. It cannot change person ID association.
        bikes = None if args.no_rider_check else YOLO(str(weights))
        seen_ids = set()
        tick = time.monotonic()
        with (out / "tracks.csv").open("w", newline="", encoding="utf-8") as file:
            writer = csv.writer(file, lineterminator="\n")
            writer.writerow(["frame", "id", "left", "top", "right", "bottom", "score", "rider"])
            while completed < target:
                ok, frame = cap.read()
                if not ok:
                    raise RuntimeError(f"Decode ended at frame {first+completed}, expected {first+target}.")
                if not completed:
                    h, w = frame.shape[:2]
                    meta.update(width=w, height=h)
                n = first + completed
                if completed == 0 or n == round(70 * fps):
                    if not cv2.imwrite(str(out / "reference.png"), frame):
                        raise IOError("Could not save reference.png")
                    meta["referenceFrame"] = n
                result = model.track(frame, device=0, classes=[0], imgsz=args.imgsz,
                                     conf=0.1, tracker=str(tracker), persist=True,
                                     save=False, show=False, verbose=False)[0]
                if not completed and verify_ort:
                    tracker_list = getattr(model.predictor, "trackers", [])
                    if not tracker_list:
                        raise RuntimeError("Missing tracker session")
                    for active in tracker_list:
                        base = getattr(getattr(active, "encoder", None), "model", None)
                        session = getattr(base, "session", None)
                        providers = session.get_providers() if session is not None else []
                        print(f"ReID execution providers: {providers}", flush=True)
                        if "CUDAExecutionProvider" not in providers:
                            raise RuntimeError("ReID CUDA unavailable. Check the F: environment.")
                if result.boxes is not None and result.boxes.is_track:
                    observe = bikes is not None and completed % 5 == 0
                    vehicles = rows(bikes.predict(frame, device=0, classes=[1, 3], imgsz=min(args.imgsz, 1280),
                                                 conf=0.35, save=False, verbose=False)[0]) if observe else ()
                    for box in rows(result):
                        l, t, r, b, ident, score, kind = box
                        if int(kind) != 0 or r <= l or b <= t:
                            continue
                        vote = ride_vote(box, vehicles) if observe else -1
                        seen_ids.add(int(ident))
                        writer.writerow([n, int(ident), f"{l:.2f}", f"{t:.2f}", f"{r:.2f}", f"{b:.2f}",
                                         f"{score:.4f}", vote])
                completed += 1
                now = time.monotonic()
                if completed == 1 or now - tick >= 5:
                    rate = completed/max(.001, now-started)
                    print(f"{completed}/{target} | {rate:.1f} FPS | ETA {(target-completed)/rate/60:.1f} min", flush=True)
                    file.flush()
                    tick = now
        meta["rawIds"] = len(seen_ids)
        status = "completed"
    except KeyboardInterrupt:
        status = "interrupted"
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        meta["error"] = str(exc)
    finally:
        cap.release()
        if out is not None:
            meta.update(frames=completed, status=status, elapsed=round(time.monotonic()-started, 2))
            (out / "run.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
            if status == "completed":
                tmp = out / "pointer.tmp"
                tmp.write_text(out.name, encoding="utf-8")
                os.replace(tmp, out.parent / "latest.txt")
                print("Ready for Unity. Press Play or Reload in RoadHeat.")
            else:
                print("Incomplete export. The previous Unity dataset is still selected.")
            print(f"{status}: {completed} frames | {out}", flush=True)
    return 0 if status == "completed" else (130 if status == "interrupted" else 2)


if __name__ == "__main__":
    raise SystemExit(export())
