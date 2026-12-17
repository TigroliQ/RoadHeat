@echo off
setlocal
for %%I in ("%~dp0.") do set "PROJECT_DIR=%%~fI"
if not defined ROADHEAT_DATA set "ROADHEAT_DATA=%PROJECT_DIR%\unity_data"
set "WIND_EXE=%ROADHEAT_PYTHON%"
if not defined WIND_EXE if exist "%PROJECT_DIR%\.env\python.exe" set "WIND_EXE=%PROJECT_DIR%\.env\python.exe"
if not defined WIND_EXE if exist "F:\CondaEnvs\walking-yolo\python.exe" set "WIND_EXE=F:\CondaEnvs\walking-yolo\python.exe"
if not defined WIND_EXE if defined CONDA_PREFIX if exist "%CONDA_PREFIX%\python.exe" set "WIND_EXE=%CONDA_PREFIX%\python.exe"
if not defined WIND_EXE goto use_path
for %%P in ("%WIND_EXE%") do set "WIND_PYTHON_DIR=%%~dpP"
set "PATH=%WIND_PYTHON_DIR%;%WIND_PYTHON_DIR%Library\bin;%WIND_PYTHON_DIR%Scripts;%PATH%"
goto run
:use_path
set "WIND_EXE=python"
:run
"%WIND_EXE%" -u "%~dp0camera_motion.py" %*
exit /b %errorlevel%
