from pathlib import Path
import cv2
import numpy as np
import onnxruntime as ort
import torch
from ultralytics import YOLO

root = Path(__file__).resolve().parent
print(f"OpenCV {cv2.__version__}; torch {torch.__version__}; ONNX Runtime {ort.__version__}")
if not torch.cuda.is_available():
    raise SystemExit("NVIDIA CUDA is not available. Check the NVIDIA driver and CUDA-enabled PyTorch build.")
print("GPU:", torch.cuda.get_device_name(0))
torch.ones(1, device="cuda:0").sum().item()
ort.preload_dlls()
reid = ort.InferenceSession(str(root / "yolo26n-reid.onnx"), providers=["CUDAExecutionProvider", "CPUExecutionProvider"])
if "CUDAExecutionProvider" not in reid.get_providers():
    raise SystemExit("ONNX ReID is not using CUDA. Check the NVIDIA driver and the environment.")
model = YOLO(str(root / "yolo26n.pt"))
model.predict(np.zeros((320, 320, 3), dtype=np.uint8), device=0, imgsz=320, verbose=False)
print("OK: CUDA, YOLO and ONNX ReID are ready.")
