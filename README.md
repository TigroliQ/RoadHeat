# RoadHeat

RoadHeat visualises pedestrian movement on the Tietgensgade bridge in Copenhagen. A Python exporter tracks people in a fixed-camera recording. Unity counts each track ID once when the estimated position of the person's feet first touches or enters the roadway. The camera and aerial heatmaps show where different tracks passed on the roadway. Waiting in one spot does not repeatedly add weight to that location.

## Open the Unity project

1. In Unity Hub select **Add project from disk** and open `RoadHeatUnity`. The project was developed with Unity **6000.5.3f1**.
2. Open `Assets/RoadHeat/RoadHeat.unity` for standard playback or `Assets/RoadHeatWind/WindRoad.unity` for camera-motion compensation. With no data selected, the project provides a synthetic demo.
3. For an existing run, select **RoadHeat** or **WindRoad** in the Hierarchy. In the Inspector, set **Data Root** to the absolute path of your `unity_data` directory. **Specific Run** can select a particular completed export. For the wind scene select its job directory containing `motion.csv`. Press **Play**.
4. Scrub or pause to inspect road IDs at a particular frame. **Final heat** displays the entire selected interval in **Camera** or **Top view**. **Export PNG + CSV** writes the images, trajectory data and settings to a timestamped export folder.

## Process the recording on Windows

The original C0027.MP4 is supplied separately. The repository includes both original model files, the Windows dependency specification and the tracker configuration. The tested desktop used an RTX 3070, Python 3.11.16, PyTorch 2.7.1+cu128, Ultralytics 8.4.159 and ONNX Runtime GPU 1.26.0.

1. With Conda installed, run `Setup-Windows.cmd` to create the environment in the checkout. The export launchers also recognise the original desktop environment at `F:\CondaEnvs\walking-yolo`. Set `ROADHEAT_PYTHON` to the full path of a compatible Python executable to use another environment.
2. Put `C0027.MP4` beside `01_TEST.cmd`, or set `ROADHEAT_VIDEO` to its absolute path. The original desktop path `F:\Universitet\C0027.MP4` is also recognised.
3. Run **01_TEST.cmd** for the 01:00–01:30 clip, or **02_FULL.cmd** for the whole recording. Data is written to `unity_data` inside the checkout.
4. Run **03_WIND_TEST.cmd** or **04_WIND_FULL.cmd** on the matching completed tracking export. This stage reuses the saved IDs and reads the source video to estimate camera motion. To use a previous data directory, set `ROADHEAT_DATA` to its full path before starting the wind command.

The original Russian guides are [START_RU.txt](START_RU.txt) and [Ветер_Инструкция.txt](Ветер_Инструкция.txt). Their absolute paths describe the original workstation. [START-HERE.txt](START-HERE.txt) covers the standalone tracking and distance diagnostics.

## Results and study materials

| Location | Contents |
| --- | --- |
| [Tracking test](results/tracking-test/) | Recorded 750-frame diagnostic summary and four comparison images from 01:10. Its 72 distinct tracker IDs cover the whole frame. Unity applies the roadway boundary separately. |
| [Results](results/) | Guide to the full field export and the source of each result. |
| [Calibration](docs/calibration/) | Camera-to-aerial check and the roadway boundary figures. |
| [User study](docs/user-testing/) | English and Russian study reports, moderator guides and separately labelled teaching templates. |

Unity maps on-road footpoints to the road plane with a homography. The aerial image is a north-up Esri World Imagery view of Tietgensgade (Denmark_2012). The ten preset reference-point pairs are approximate. A single pedestrian can acquire multiple tracker IDs after an interruption.

## Model files and map attribution

| Model | Purpose | SHA-256 |
| --- | --- | --- |
| `yolo26n.pt` | YOLO26n person detector | `9b09cc8bf347f0fc8a5f7657480587f25db09b34bf33b0652110fb03a8ad4fef` |
| `yolo26n-reid.onnx` | TrackTrack appearance encoder | `8529c383197ae4c468eda535d1b165f8b4162cf17bf5fbcff49c7cb6455bc0bb` |

The model files come from the working desktop project. The [AGPL-3.0 text](docs/third-party/Ultralytics-AGPL-3.0.txt) accompanies the model files. See [Ultralytics model licensing](https://www.ultralytics.com/license) and [multi-object tracking documentation](https://docs.ultralytics.com/modes/track/).

Map image © 2026 Esri and its licensors. Esri World Imagery, Denmark_2012. The static image is used in this academic project with attribution. See [Esri terms for static maps](https://doc.esri.com/en/arcgis-online/latest/reference/static-maps.html).
