@echo off
setlocal
call "%~dp0run_export.cmd" --start 0 --duration 0 --imgsz 1280
if errorlevel 1 goto failed
echo Full recording ready. Press Play or Reload in RoadHeat.
pause
exit /b 0
:failed
echo Export not completed. Check the message above.
pause
exit /b 1
