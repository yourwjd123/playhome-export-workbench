@echo off
cd /d "%~dp0"
if exist "PlayHomeExportWorkbench.exe" (start "" "%~dp0PlayHomeExportWorkbench.exe" & exit /b)
if exist "dist\PlayHomeExportWorkbench\PlayHomeExportWorkbench.exe" (start "" "%~dp0dist\PlayHomeExportWorkbench\PlayHomeExportWorkbench.exe" & exit /b)
where py >nul 2>nul
if not errorlevel 1 (py -3 bootstrap.py) else (python bootstrap.py)
if errorlevel 1 pause
