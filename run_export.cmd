@echo off
setlocal
for %%I in ("%~dp0.") do set "PROJECT_DIR=%%~fI"
set "TRACK_PYTHON=%ROADHEAT_PYTHON%"
if not defined TRACK_PYTHON if exist "%PROJECT_DIR%\.env\python.exe" set "TRACK_PYTHON=%PROJECT_DIR%\.env\python.exe"
if not defined TRACK_PYTHON if exist "F:\CondaEnvs\walking-yolo\python.exe" set "TRACK_PYTHON=F:\CondaEnvs\walking-yolo\python.exe"
if not defined TRACK_PYTHON if defined CONDA_PREFIX if exist "%CONDA_PREFIX%\python.exe" set "TRACK_PYTHON=%CONDA_PREFIX%\python.exe"
if not defined TRACK_PYTHON goto noenv
if not exist "%TRACK_PYTHON%" goto noenv
set "TRACK_VIDEO=%ROADHEAT_VIDEO%"
if not defined TRACK_VIDEO if exist "%PROJECT_DIR%\C0027.MP4" set "TRACK_VIDEO=%PROJECT_DIR%\C0027.MP4"
if not defined TRACK_VIDEO set "TRACK_VIDEO=F:\Universitet\C0027.MP4"
if not exist "%TRACK_VIDEO%" goto novideo
for %%I in ("%TRACK_PYTHON%") do set "TRACK_ENV=%%~dpI"
set "PATH=%TRACK_ENV%;%TRACK_ENV%Library\bin;%TRACK_ENV%Scripts;%PATH%"
"%TRACK_PYTHON%" -u "%PROJECT_DIR%\export_unity.py" "%TRACK_VIDEO%" --project "%PROJECT_DIR%" %*
exit /b %errorlevel%
:noenv
echo Run Setup-Windows.cmd or set ROADHEAT_PYTHON to the full path of python.exe.
exit /b 2
:novideo
echo Put C0027.MP4 beside this script or set ROADHEAT_VIDEO to its full path.
exit /b 2
