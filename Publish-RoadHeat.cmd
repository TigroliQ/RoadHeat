@echo off
setlocal
cd /d "%~dp0"
set "PATH=%PATH%;%ProgramFiles%\Git\cmd;%ProgramFiles%\GitHub CLI"
set "PYTHONUTF8=1"
if exist "F:\CondaEnvs\walking-yolo\python.exe" goto known
if exist "%~dp0.env\python.exe" goto inproject
where py.exe >nul 2>nul
if not errorlevel 1 goto launcher
python.exe -B "%~dp0tools\publish.py" %*
goto finished
:known
"F:\CondaEnvs\walking-yolo\python.exe" -B "%~dp0tools\publish.py" %*
goto finished
:inproject
"%~dp0.env\python.exe" -B "%~dp0tools\publish.py" %*
goto finished
:launcher
py -3 -B "%~dp0tools\publish.py" %*
:finished
set "PUBLISH_CODE=%ERRORLEVEL%"
pause
exit /b %PUBLISH_CODE%
