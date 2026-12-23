@echo off
rem Builds dist\Sastry_Labs_Serial_Monitor.exe
cd /d "%~dp0"
if not exist .venv (python -m venv .venv && .venv\Scripts\python -m pip install -r requirements.txt)
.venv\Scripts\python make_icon.py || exit /b 1
.venv\Scripts\python -m PyInstaller --noconfirm --clean --onefile --windowed --noupx --name Sastry_Labs_Serial_Monitor --icon icon.ico --version-file version.txt --add-data "icon.ico;." --add-data "LICENSE;." --add-data "THIRD_PARTY_LICENSES.txt;." --collect-data customtkinter --exclude-module PIL app.py
