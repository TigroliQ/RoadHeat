"""Test distant pedestrians with the existing YOLO/TrackTrack environment.

Place beside custom_tracker.yaml, yolo26n.pt and yolo26n-reid.onnx.
Example (seconds refer to the ORIGINAL video):
    python run_tracking_far.py "F:\\Universitet\\C0027.MP4" --start 60 --duration 30

Defaults: 30-second test from 01:00, diagnostic still at 01:10, imgsz=1280.
After checking quality, --start 0 --duration 0 processes the whole video.
Original project files are read only. Each run has its own output directory.
"""

import argparse
import json
import math
import os
import time
from datetime import datetime
from pathlib import Path


def nonnegative(value):
    number = float(value)
    if not math.isfinite(number) or number < 0:
        raise argparse.ArgumentTypeError("Use a finite number of seconds >= 0.")
    return number


def timecode(seconds):
    minutes, seconds = divmod(seconds, 60)
    return f"{int(minutes):02d}:{seconds:06.3f}"


def frame_window(fps, count, start, duration):
    first = int(round(start * fps))
    if count > 0 and first >= count:
        raise ValueError("The start time is beyond the end of the video.")
    remaining = max(count - first, 0) if count > 0 else None
    requested = max(1, int(round(duration * fps))) if duration > 0 else None
    length = min(remaining, requested) if remaining is not None and requested is not None else (
        remaining if requested is None else requested
    )
    return first, length


def seek(capture, frame_number, cv2):
    if not capture.set(cv2.CAP_PROP_POS_FRAMES, frame_number):
        raise RuntimeError(f"Video decoder could not seek to frame {frame_number}.")
    actual = capture.get(cv2.CAP_PROP_POS_FRAMES)
    if not math.isfinite(actual) or abs(actual - frame_number) > 1:
        raise RuntimeError(f"Video decoder sought to {actual}, expected {frame_number}.")


def annotate(frame, result, title, tracking=False):
    """Use small labels so distant pedestrians remain visible; draw IDs only in tracking mode."""
    import cv2

    image = frame.copy()
    ids = set()
    boxes = result.boxes
    if boxes is not None and (not tracking or boxes.is_track):
        for row in boxes.data.detach().cpu().numpy():
            x1, y1, x2, y2 = (int(round(float(v))) for v in row[:4])
            if tracking:
                ident, confidence = int(row[4]), float(row[5])
                ids.add(ident)
                text = f"{ident} {confidence:.2f}"
                color = (0, 230, 0)
            else:
                confidence = float(row[4])
                text = f"{confidence:.2f}"
                color = (0, 210, 255)
            cv2.rectangle(image, (x1, y1), (x2, y2), color, 1)
            cv2.putText(image, text, (max(x1, 0), max(14, y1 - 4)),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 0, 0), 2, cv2.LINE_AA)
            cv2.putText(image, text, (max(x1, 0), max(14, y1 - 4)),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.4, color, 1, cv2.LINE_AA)
    cv2.rectangle(image, (0, 0), (image.shape[1], 29), (20, 20, 20), -1)
    cv2.putText(image, title, (9, 20), cv2.FONT_HERSHEY_SIMPLEX, 0.5,
                (255, 255, 255), 1, cv2.LINE_AA)
    return image, ids


def save_image(path, image, cv2):
    if not cv2.imwrite(str(path), image):
        raise RuntimeError(f"Could not save image: {path}")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("video", help="Original video, not the already annotated result.")
    parser.add_argument("--start", type=nonnegative, default=60, help="Start in seconds (default: 60).")
    parser.add_argument("--duration", type=nonnegative, default=30, help="Seconds to process; 0 = to EOF (default: 30).")
    parser.add_argument("--sample-at", type=nonnegative, help="Original-video second for diagnostic stills (default: start + 10).")
    parser.add_argument("--imgsz", type=int, default=1280, help="Tracking inference size (default: 1280).")
    parser.add_argument("--model", default="yolo26n.pt", help="Existing local detection model, relative to this script.")
    parser.add_argument("--skip-snapshots", action="store_true", help="Skip the three detection-only comparison images.")
    parser.add_argument("--preview", action="store_true", help="Also show a live preview; Q stops and saves partial results.")
    args = parser.parse_args(argv)
    if args.imgsz < 32 or args.imgsz % 32:
        parser.error("--imgsz must be a positive multiple of 32, e.g. 1280 or 1920.")

    project_dir = Path(__file__).resolve().parent
    def local(value):
        path = Path(value).expanduser()
        return (path if path.is_absolute() else project_dir / path).resolve()

    source, weights, original_config = local(args.video), local(args.model), local("custom_tracker.yaml")
    for path in (source, weights, original_config):
        if not path.is_file():
            parser.error(f"File not found: {path}")

    import cv2
    import torch
    import yaml
    from ultralytics import YOLO

    config = yaml.safe_load(original_config.read_text(encoding="utf-8-sig"))
    if not isinstance(config, dict) or config.get("tracker_type") != "tracktrack":
        parser.error("This test expects the project's TrackTrack configuration.")
    before = {key: config.get(key) for key in ("track_high_thresh", "track_low_thresh", "new_track_thresh")}
    # Candidate settings for evaluation, not a claim of validated accuracy.
    config.update(track_high_thresh=0.25, track_low_thresh=0.1, new_track_thresh=0.35)
    check_reid = False
    if config.get("with_reid") and config.get("model") not in (None, "auto"):
        reid = local(config["model"])
        if not reid.is_file():
            parser.error(f"ReID model not found: {reid}")
        config["model"] = str(reid)
        if reid.suffix.lower() == ".onnx":
            import onnxruntime as ort
            ort.preload_dlls()
            check_reid = True
    if not torch.cuda.is_available():
        parser.error('CUDA unavailable. Run Setup-Windows.cmd and check the NVIDIA driver.')
    torch.ones(1, device="cuda:0").sum().item()

    capture = cv2.VideoCapture(str(source))
    writer = None
    output_dir = None
    summary = {}
    processed, unique_ids = 0, set()
    status = "failed"
    started = time.monotonic()
    try:
        if not capture.isOpened():
            raise RuntimeError(f"Cannot open video: {source}")
        fps = capture.get(cv2.CAP_PROP_FPS)
        if not math.isfinite(fps) or fps <= 0:
            raise RuntimeError("Invalid source FPS; cannot preserve playback timing.")
        count_value = capture.get(cv2.CAP_PROP_FRAME_COUNT)
        count = int(count_value) if math.isfinite(count_value) and count_value > 0 else 0
        first, planned = frame_window(fps, count, args.start, args.duration)
        sample = int(round(args.sample_at * fps)) if args.sample_at is not None else first + int(round(10 * fps))
        if args.sample_at is None and planned is not None:
            sample = min(sample, first + planned - 1)
        if sample < first or (planned is not None and sample >= first + planned):
            raise ValueError("--sample-at must fall inside the requested video segment.")

        os.chdir(project_dir)
        output_dir = project_dir / "runs" / f"far_{source.stem}_{datetime.now():%Y%m%d_%H%M%S_%f}"
        output_dir.mkdir(parents=True, exist_ok=False)
        effective = output_dir / "tracker_test.yaml"
        effective.write_text(yaml.safe_dump(config, sort_keys=False), encoding="utf-8")
        summary = {"video": str(source), "model": str(weights), "fps": fps,
                   "source_frames_metadata": count, "start_frame_zero_based": first,
                   "frames_planned": planned, "diagnostic_frame_zero_based": sample,
                   "imgsz": args.imgsz, "conf": 0.1, "old_thresholds": before,
                   "test_thresholds": {key: config[key] for key in before},
                   "tracker_config": str(effective), "gpu": torch.cuda.get_device_name(0),
                   "pytorch": torch.__version__, "cuda": torch.version.cuda}
        print(f"Results: {output_dir}", flush=True)
        print(f"Segment starts at {timecode(first / fps)}; frames planned: {planned or 'until EOF'}", flush=True)
        print(f"GPU: {summary['gpu']}; imgsz={args.imgsz}; detector conf=0.1", flush=True)
        print("Trial tracker thresholds: high=0.25, low=0.10, new=0.35", flush=True)
        print("Ctrl+C stops and finalizes partial results.", flush=True)
        model = YOLO(str(weights))

        if not args.skip_snapshots:
            seek(capture, sample, cv2)
            readable, frame = capture.read()
            if not readable:
                raise RuntimeError("Cannot decode the requested diagnostic frame.")
            save_image(output_dir / "00_original.png", frame, cv2)
            for index, size in enumerate((640, 1280, 1920), start=1):
                print(f"Detection-only comparison at {timecode(sample / fps)}: imgsz={size}", flush=True)
                result = model.predict(frame, device=0, classes=[0], imgsz=size,
                                       conf=0.1, save=False, verbose=False)[0]
                image, _ = annotate(frame, result, f"DETECTION ONLY | {timecode(sample / fps)} | imgsz={size} | conf=0.10 | no tracker")
                save_image(output_dir / f"{index:02d}_detection_{size}.png", image, cv2)
            del result, image, frame

        seek(capture, first, cv2)
        tracking_started = time.monotonic()
        last_progress = tracking_started
        while planned is None or processed < planned:
            readable, frame = capture.read()
            if not readable:
                if processed == 0:
                    raise RuntimeError("No frames decoded in the requested segment.")
                status = "completed" if planned is None else "ended_early"
                break
            if writer is None:
                height, width = frame.shape[:2]
                summary.update(width=width, height=height)
                writer = cv2.VideoWriter(str(output_dir / "tracking_test.mp4"),
                                         cv2.VideoWriter_fourcc(*"mp4v"), fps, (width, height))
                if not writer.isOpened():
                    raise RuntimeError("Cannot create tracking_test.mp4 with the mp4v codec.")
            result = model.track(frame, device=0, classes=[0], imgsz=args.imgsz,
                                 conf=0.1, tracker=str(effective), persist=True,
                                 save=False, show=False, verbose=False)[0]
            if processed == 0 and check_reid:
                trackers = getattr(model.predictor, "trackers", [])
                if not trackers:
                    raise RuntimeError("No tracker was initialized.")
                for active in trackers:
                    backend = getattr(getattr(active, "encoder", None), "model", None)
                    session = getattr(backend, "session", None)
                    providers = session.get_providers() if session is not None else []
                    print(f"ReID execution providers: {providers}", flush=True)
                    if "CUDAExecutionProvider" not in providers:
                        raise RuntimeError("ReID CUDA unavailable. Check the activated environment before a long run.")
                summary["reid_providers"] = providers
            source_frame = first + processed
            rendered, ids = annotate(frame, result,
                f"TRACKS | source {timecode(source_frame / fps)} | imgsz={args.imgsz} | new-track threshold 0.35", tracking=True)
            writer.write(rendered)
            if source_frame == sample:
                save_image(output_dir / f"04_tracking_{args.imgsz}.png", rendered, cv2)
            unique_ids.update(ids)
            processed += 1
            now = time.monotonic()
            if processed == 1 or now - last_progress >= 5:
                rate = processed / max(now - tracking_started, 0.001)
                eta = f"; ETA {(planned - processed) / rate / 60:.1f} min" if planned is not None else ""
                print(f"{processed}/{planned or '?'} frames | {rate:.1f} FPS{eta} | IDs: {len(unique_ids)}", flush=True)
                last_progress = now
            if args.preview:
                cv2.imshow("Distant pedestrian test - Q to stop", rendered)
                if cv2.waitKey(1) & 0xFF == ord("q"):
                    status = "interrupted"
                    break
        else:
            status = "completed"
    except KeyboardInterrupt:
        status = "interrupted"
        print("Stopped. Finalizing partial results...", flush=True)
    except Exception as error:
        summary["error"] = str(error)
        print(f"ERROR: {error}", flush=True)
    finally:
        capture.release()
        if writer is not None:
            writer.release()
        if args.preview:
            cv2.destroyAllWindows()
        if output_dir is not None:
            summary.update(status=status, frames_processed=processed,
                           elapsed_seconds=round(time.monotonic() - started, 2),
                           unique_track_ids=len(unique_ids), ids=sorted(unique_ids),
                           notes=["Track IDs are not a verified count of different people.",
                                  "Video has no original audio; frame rate and frame dimensions are preserved.",
                                  "Lower tracker thresholds can increase false positives and identity switches.",
                                  "Detection-only stills do not apply the tracker thresholds.",
                                  "The tracking test starts with fresh IDs at the segment start."])
            (output_dir / "test_summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
            print(f"Status: {status}; frames: {processed}; IDs: {len(unique_ids)}", flush=True)
            print(f"Results: {output_dir}", flush=True)
    return 0 if status == "completed" else (130 if status == "interrupted" else 2)


if __name__ == "__main__":
    raise SystemExit(main())
