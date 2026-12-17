@echo off
setlocal
cd /d "%~dp0"
set "ENV=%~dp0.env"
set "PYTHONNOUSERSITE=1"
call "%~dp0find_conda.cmd"
if errorlevel 1 goto failed
if exist "%ENV%\python.exe" goto existing
echo Creating a separate Windows environment in "%ENV%" ...
call "%YOLO_CONDA%" env create --prefix "%ENV%" --file "%~dp0environment-win64.yml" --yes
if errorlevel 1 goto failed
goto check
:existing
echo Found the environment in this project folder. Checking it without changing it.
:check
call "%YOLO_CONDA%" run --no-capture-output --prefix "%ENV%" python -B -m pip check
if errorlevel 1 goto failed
call "%YOLO_CONDA%" run --no-capture-output --prefix "%ENV%" python -B "%~dp0check_environment.py"
if errorlevel 1 goto failed
echo.
echo Setup verified. Run Run-Far-Test.cmd or follow START-HERE.txt.
pause
exit /b 0
:failed
echo.
echo Setup did not finish. Copy the error above. Your old environment was not changed.
echo If this was a new install interrupted midway, use a fresh extraction folder for the retry.
pause
exit /b 1
