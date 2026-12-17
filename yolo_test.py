from ultralytics import YOLO

model = YOLO("yolo26n.pt")

unique_person_ids = set()

results = model.track(
    source="pedestrians3.MOV",
    device=0,
    classes=[0],
    tracker="custom_tracker.yaml",
    persist=True,
    save=True,
    show=True,
    stream=True
)

for result in results:
    if result.boxes.id is not None:
        current_ids = result.boxes.id.int().cpu().tolist()
        unique_person_ids.update(current_ids)

print("Unik people detected:", len(unique_person_ids))
print("gotten ID:", sorted(unique_person_ids))