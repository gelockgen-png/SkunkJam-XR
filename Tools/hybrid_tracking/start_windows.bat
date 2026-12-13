@echo off
cd /d "%~dp0"
if not exist .venv\Scripts\python.exe py -3 -m venv .venv
.venv\Scripts\python.exe -m pip install -r requirements.txt
if errorlevel 1 goto end
if not exist config.json copy config.example.json config.json
.venv\Scripts\python.exe calibrate.py --printables
echo.
ipconfig
set /p BIND=Enter laptop private IPv4 address:
.venv\Scripts\python.exe bridge.py --bind %BIND%
:end
pause
