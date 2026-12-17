"""Run the existing pedestrian tracker on a local video.

Keep this script beside yolo26n.pt, custom_tracker.yaml and yolo26n-reid.onnx.
Examples:
    python run_tracking.py "pedestrians.mp4"
    python run_tracking.py "D:\\Videos\\recording.mp4" --no-preview
"""

import argparse
import math
import os
import time
from datetime import datetime
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description="Track people using your existing YOLO and TrackTrack settings.")
    parser.add_argument("video", help="Video path; relative paths are resolved beside this script.")
    parser.add_argument("--no-preview", action="store_true", help="Save the annotated video without displaying it live.")
    args = parser.parse_args()

    project_dir = Path(__file__).resolve().parent
    source = Path(args.video).expanduser()
    source = (source if source.is_absolute() else project_dir / source).resolve()
    weights = project_dir / "yolo26n.pt"
    tracker = project_dir / "custom_tracker.yaml"
    for path in (source, weights, tracker):
        if not path.is_file():
            parser.error(f"File not found: {path}")

    import cv2
    import torch
    import yaml
    from ultralytics import YOLO

    config = yaml.safe_load(tracker.read_text(encoding="utf-8-sig"))
    check_reid_cuda = False
    if config.get("with_reid") and config.get("model") not in (None, "auto"):
        reid = Path(config["model"])
        reid = reid if reid.is_absolute() else project_dir / reid
        if not reid.is_file():
            parser.error(f"ReID model not found: {reid}")
        if reid.suffix.lower() == ".onnx":
            import onnxruntime as ort

            # With matching CUDA/cuDNN builds, load ONNX Runtime's DLLs from PyTorch.
            ort.preload_dlls()
            check_reid_cuda = True
    if not torch.cuda.is_available():
        parser.error("CUDA is unavailable. Activate the walking-yolo environment and check PyTorch.")
    # Verify an actual CUDA operation, not just device discovery.
    torch.ones(1, device="cuda:0").sum().item()

    capture = cv2.VideoCapture(str(source))
    try:
        if not capture.isOpened():
            parser.error(f"Cannot open video: {source}")
        fps = capture.get(cv2.CAP_PROP_FPS)
        if not math.isfinite(fps) or fps <= 0:
            parser.error("The video has no valid FPS metadata; cannot save reliable playback timing.")
        count = capture.get(cv2.CAP_PROP_FRAME_COUNT)
        total_frames = int(count) if math.isfinite(count) and count > 0 else 0
        width = int(capture.get(cv2.CAP_PROP_FRAME_WIDTH))
        height = int(capture.get(cv2.CAP_PROP_FRAME_HEIGHT))
        readable, _ = capture.read()
        if not readable:
            parser.error("The video opens, but its first frame cannot be decoded.")
    finally:
        capture.release()

    # Preserve the relative ReID model path in the original tracker configuration.
    os.chdir(project_dir)
    run_name = f"{source.stem}_{datetime.now():%Y%m%d_%H%M%S_%f}"
    output_dir = project_dir / "runs" / run_name
    output_dir.mkdir(parents=True, exist_ok=False)
    print(f"Video: {source}", flush=True)
    print(f"Source: {width}x{height}, {fps:.3f} FPS, approximately {total_frames} frames", flush=True)
    print(f"GPU: {torch.cuda.get_device_name(0)}", flush=True)
    print(f"PyTorch: {torch.__version__}; CUDA build: {torch.version.cuda}", flush=True)
    print(f"Results: {output_dir}", flush=True)
    print("Initial model loading may take a moment. Ctrl+C stops the run and finalizes partial output.", flush=True)

    model = YOLO(str(weights))
    results = model.track(
        source=str(source),
        device=0,
        classes=[0],
        tracker=str(tracker),
        persist=True,
        save=True,
        show=not args.no_preview,
        stream=True,
        verbose=False,
        project=str(project_dir / "runs"),
        name=run_name,
        exist_ok=True,
    )

    unique_ids = set()
    processed = 0
    status = "failed"
    started = time.monotonic()
    last_progress = started
    try:
        for result in results:
            processed += 1
            if processed == 1:
                if check_reid_cuda:
                    for active_tracker in model.predictor.trackers:
                        encoder = getattr(active_tracker, "encoder", None)
                        backend = getattr(encoder, "model", None)
                        session = getattr(backend, "session", None)
                        providers = session.get_providers() if session is not None else []
                        print(f"ReID execution providers: {providers}", flush=True)
                        if "CUDAExecutionProvider" not in providers:
                            raise RuntimeError(
                                "ReID is not using CUDA. Stopping before processing the full video. "
                                "Use matching CUDA/cuDNN builds of PyTorch and ONNX Runtime."
                            )
                for writer in getattr(model.predictor, "vid_writer", {}).values():
                    if not writer.isOpened():
                        raise RuntimeError("The annotated video could not be opened for writing.")
            if result.boxes is not None and result.boxes.id is not None:
                unique_ids.update(result.boxes.id.int().cpu().tolist())
            now = time.monotonic()
            if processed == 1 or now - last_progress >= 5:
                rate = processed / max(now - started, 0.001)
                progress = f"{processed}/{total_frames} frames" if total_frames else f"{processed} frames"
                if total_frames:
                    remaining = max(total_frames - processed, 0) / rate / 60
                    progress += f" ({min(processed / total_frames, 1):.1%}), ETA about {remaining:.1f} min"
                print(f"{progress} | {rate:.1f} FPS | unique track IDs: {len(unique_ids)}", flush=True)
                last_progress = now
        if not processed:
            raise RuntimeError("No video frames were processed.")
        status = "completed" if not total_frames or processed >= total_frames else "ended_early"
        if status == "ended_early":
            print("The run ended before the frame count reported by the video. Check for early stopping or decoding errors.", flush=True)
    except KeyboardInterrupt:
        status = "interrupted"
        print("Stopped. Finalizing partial results...", flush=True)
    finally:
        # Ultralytics normally releases writers at EOF; also release them after an interrupted generator.
        try:
            results.close()
        finally:
            predictor = getattr(model, "predictor", None)
            for writer in getattr(predictor, "vid_writer", {}).values():
                writer.release()
            video_capture = getattr(getattr(predictor, "dataset", None), "cap", None)
            if video_capture is not None:
                video_capture.release()
            if not args.no_preview:
                cv2.destroyAllWindows()
            summary = (
                f"Status: {status}\nVideo: {source}\nFrames processed: {processed}\n"
                f"Source frame count (metadata): {total_frames}\n"
                f"Elapsed seconds: {time.monotonic() - started:.1f}\n"
                f"Unique track IDs: {len(unique_ids)}\nIDs: {sorted(unique_ids)}\n\n"
                "Track IDs are not a verified count of distinct people. A person can receive a new ID after tracking loss.\n"
                "Annotated video is saved without the original audio.\n"
            )
            (output_dir / "tracking_summary.txt").write_text(summary, encoding="utf-8")
            print(f"Status: {status}; processed {processed} frames; unique track IDs: {len(unique_ids)}", flush=True)
            print(f"Results: {output_dir}", flush=True)
    return 0 if status == "completed" else (130 if status == "interrupted" else 2)


if __name__ == "__main__":
    raise SystemExit(main())
