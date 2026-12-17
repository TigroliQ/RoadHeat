@echo off
setlocal
call "%~dp0run_export.cmd" --start 60 --duration 30 --imgsz 1280
if errorlevel 1 goto failed
echo Test ready. Open RoadHeat.unity and press Play, or click Reload in the scene.
pause
exit /b 0
:failed
echo Test failed. Check the message above.
pause
exit /b 1
