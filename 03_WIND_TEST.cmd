@echo off
setlocal
call "%~dp0wind_run.cmd" --mode test --show-check %*
set "WIND_RESULT=%errorlevel%"
pause
exit /b %WIND_RESULT%
