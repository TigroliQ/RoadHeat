@echo off
if defined CONDA_EXE if exist "%CONDA_EXE%" set "YOLO_CONDA=%CONDA_EXE%"
if not defined YOLO_CONDA for /f "delims=" %%I in ('where conda.exe 2^>nul') do if not defined YOLO_CONDA set "YOLO_CONDA=%%I"
if not defined YOLO_CONDA for %%I in ("%USERPROFILE%\miniconda3" "%USERPROFILE%\anaconda3" "%USERPROFILE%\miniforge3" "%LOCALAPPDATA%\miniconda3" "%LOCALAPPDATA%\anaconda3" "%PROGRAMDATA%\miniconda3" "%PROGRAMDATA%\anaconda3" "%ProgramFiles%\Anaconda3") do if not defined YOLO_CONDA if exist "%%~I\Scripts\conda.exe" set "YOLO_CONDA=%%~I\Scripts\conda.exe"
if defined YOLO_CONDA exit /b 0
echo Conda not found. Open your Anaconda/Miniconda Prompt and run Setup-Windows.cmd from this project folder.
exit /b 1
