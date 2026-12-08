@echo off
setlocal EnableDelayedExpansion
rem ---------------------------------------------------------------------------
rem  XbligPort setup: downloads FNA, the Xbox LIVE stubs, FNA's native libraries
rem  and FFmpeg, then builds the converter into the "tool" folder.
rem ---------------------------------------------------------------------------
cd /d "%~dp0"
set LOG=%~dp0setup.log
echo XbligPort setup %date% %time% > "%LOG%"

where git >nul 2>nul || (call :fail "Git is required: https://git-scm.com" & goto :end)
where dotnet >nul 2>nul || (call :fail ".NET 8 SDK is required: https://dotnet.microsoft.com/download" & goto :end)
if not exist deps mkdir deps

echo [1/6] FNA source...
if not exist deps\FNA\FNA.NetFramework.csproj (
  git clone --recursive --shallow-submodules --depth 1 --branch 26.11 https://github.com/FNA-XNA/FNA deps\FNA >> "%LOG%" 2>&1 || (call :fail "could not download FNA" & goto :end)
)

echo [2/6] FNA.NetStub source...
if not exist deps\FNA.NetStub (
  git clone https://github.com/FNA-XNA/FNA.NetStub deps\FNA.NetStub >> "%LOG%" 2>&1 || (call :fail "could not download FNA.NetStub" & goto :end)
  git -C deps\FNA.NetStub checkout -q 8ccb6c8f0fd34e4369e366d1153e5247f9e72fe7 >> "%LOG%" 2>&1 || (call :fail "could not check out the tested FNA.NetStub version" & goto :end)
)
call apply_patches.bat >> "%LOG%" 2>&1 || (call :fail "could not apply XbligPort's FNA changes" & goto :end)

echo [3/6] FNA native libraries (fnalibs)...
if not exist deps\fnalibs (
  where gh >nul 2>nul || (call :fail "GitHub CLI (gh) is needed to fetch fnalibs" & goto :end)
  gh auth status >> "%LOG%" 2>&1 || (call :fail "Please run 'gh auth login' once, then run setup.bat again" & goto :end)
  set RUNID=
  for /f %%i in ('gh run list -R FNA-XNA/fnalibs-dailies -w CI -s success -L 1 --json databaseId -q ".[0].databaseId" 2^>nul') do set RUNID=%%i
  if "!RUNID!"=="" for /f %%i in ('gh run list -R FNA-XNA/fnalibs-dailies -s success -L 1 --json databaseId -q ".[0].databaseId" 2^>nul') do set RUNID=%%i
  if "!RUNID!"=="" (call :fail "could not find a fnalibs build" & goto :end)
  echo fnalibs run !RUNID! >> "%LOG%"
  gh run download !RUNID! -R FNA-XNA/fnalibs-dailies -n fnalibs -D deps\fnalibs >> "%LOG%" 2>&1 || (call :fail "could not download fnalibs" & goto :end)
)

echo [4/6] FFmpeg...
if not exist deps\ffmpeg\ffmpeg.exe (
  if not exist deps\ffmpeg mkdir deps\ffmpeg
  if not exist deps\ffmpeg\ffmpeg.zip curl.exe -L --fail -o deps\ffmpeg\ffmpeg.zip https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip >> "%LOG%" 2>&1 || (call :fail "could not download FFmpeg" & goto :end)
  "%SystemRoot%\System32\tar.exe" -xf deps\ffmpeg\ffmpeg.zip -C deps\ffmpeg >> "%LOG%" 2>&1 || (call :fail "could not unpack FFmpeg" & goto :end)
  for /r deps\ffmpeg %%f in (ffmpeg.exe) do if exist "%%f" copy /y "%%f" deps\ffmpeg\ffmpeg.exe >nul
  del deps\ffmpeg\ffmpeg.zip
)

echo [5/6] Building runtime (FNA, Xbox LIVE stubs, compatibility layer)...
dotnet build src\XbligCompat\XbligCompat.csproj -c Release -o tool\runtime >> "%LOG%" 2>&1 || (call :fail "runtime build failed" & goto :end)
dotnet build src\NetStub\FNA.NetStub.csproj -c Release -o tool\runtime >> "%LOG%" 2>&1 || (call :fail "NetStub build failed" & goto :end)

echo [6/6] Building converter...
dotnet publish src\XbligPort\XbligPort.csproj -c Release -o tool >> "%LOG%" 2>&1 || (call :fail "converter build failed" & goto :end)

rem native libraries: copy the x64 and x86 folders that contain FNA3D.dll
for /f "delims=" %%d in ('dir /s /b /ad deps\fnalibs') do (
  if exist "%%d\FNA3D.dll" (
    echo %%d | findstr /i "x64 64" >nul && (if not exist tool\runtime\x64 mkdir tool\runtime\x64 & copy /y "%%d\*.dll" tool\runtime\x64 >nul)
    echo %%d | findstr /i "x86" >nul && (if not exist tool\runtime\x86 mkdir tool\runtime\x86 & copy /y "%%d\*.dll" tool\runtime\x86 >nul)
  )
)
copy /y deps\ffmpeg\ffmpeg.exe tool\ffmpeg.exe >nul
if not exist tool\runtime\x64\FNA3D.dll (call :fail "native libraries not found in deps\fnalibs" & goto :end)

rem Optional: Steam mode. Set STEAMWORKS_SDK to the Steamworks SDK's "sdk" folder.
if defined STEAMWORKS_SDK (
  copy /y "%STEAMWORKS_SDK%\redistributable_bin\win64\steam_api64.dll" tool\runtime\x64\steam_api64.dll >nul
  copy /y "%STEAMWORKS_SDK%\redistributable_bin\steam_api.dll" tool\runtime\x86\steam_api64.dll >nul
)

echo.
echo Setup complete. Drag a game package or folder onto convert.bat to convert it.
echo SETUP_OK >> "%LOG%"
goto :end

:fail
echo.
echo SETUP FAILED: %~1
echo SETUP_FAILED: %~1 >> "%LOG%"
echo See setup.log for details.
exit /b 1

:end
pause
