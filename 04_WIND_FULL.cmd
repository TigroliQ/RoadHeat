@echo off
setlocal
call "%~dp0wind_run.cmd" --mode full --show-check %*
set "WIND_RESULT=%errorlevel%"
pause
exit /b %WIND_RESULT%
