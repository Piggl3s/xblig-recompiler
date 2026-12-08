@echo off
rem Drag an Xbox Indie Game package (or a folder of them) onto this file.
rem With no argument it converts every package in the folder above this one.
cd /d "%~dp0"
if not exist tool\XbligPort.exe (echo Run setup.bat first. & pause & exit /b 1)
if "%~1"=="" (tool\XbligPort.exe convert "%~dp0..") else (tool\XbligPort.exe convert %*)
echo.
echo Converted games are in: %~dp0Converted
pause
