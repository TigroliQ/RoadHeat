# Field results

`tracking-test/` contains the real 30-second diagnostic run and the comparison frames supplied with the project. Its JSON reports 750 processed frames and 72 distinct IDs anywhere in the frame.

Use the full Unity export for roadway counts and final heatmaps. The Windows publishing launcher copies the selected C0027 export into `results/full/<export-folder>/` before it uploads. `road_ids.csv` contains one row per counted track and `road_points.csv` contains its accepted on-road positions. Large coordinate tables are stored losslessly as `.csv.gz`. The recording and the local Conda installation are separate.

The camera and overhead PNGs use independent colour scales. The full export's `summary.txt` records the number of counted IDs and, for the wind scene, whether correction was enabled. The calibration diagram in `docs/calibration/` illustrates one reference point.
