@echo off
rem Rebuilds the converter after source changes (setup.bat must have run once).
cd /d "%~dp0"
echo Rebuilding... > rebuild.log
call apply_patches.bat >> rebuild.log 2>&1 || goto :fail
dotnet build src\XbligCompat\XbligCompat.csproj -c Release -o tool\runtime >> rebuild.log 2>&1 || goto :fail
dotnet publish src\XbligPort\XbligPort.csproj -c Release -o tool >> rebuild.log 2>&1 || goto :fail
echo REBUILD_OK >> rebuild.log
exit /b 0
:fail
echo REBUILD_FAILED >> rebuild.log
type rebuild.log
pause
