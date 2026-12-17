@echo off
setlocal
cd /d "%~dp0"
set "ENV=%~dp0.env"
set "PYTHONNOUSERSITE=1"
call "%~dp0find_conda.cmd"
if errorlevel 1 goto hold
if not exist "%ENV%\python.exe" (
  echo Run Setup-Windows.cmd first.
  goto hold
)
if not "%~1"=="" goto args
if not exist "%~dp0C0027.MP4" (
  echo Copy C0027.MP4 into this folder or pass the absolute path as the first argument.
  goto hold
)
call "%YOLO_CONDA%" run --no-capture-output --prefix "%ENV%" python -B "%~dp0run_tracking_far.py" "%~dp0C0027.MP4" --start 60 --duration 30 --sample-at 70 --imgsz 1280
set "RC=%ERRORLEVEL%"
pause
exit /b %RC%
:args
call "%YOLO_CONDA%" run --no-capture-output --prefix "%ENV%" python -B "%~dp0run_tracking_far.py" %*
exit /b %ERRORLEVEL%
:hold
if "%~1"=="" pause
exit /b 1
