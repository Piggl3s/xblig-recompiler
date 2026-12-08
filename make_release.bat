@echo off
rem Builds the end-user package:
rem   release\XbligPort.zip  - a clean copy to share
rem   release\XbligPort\     - your working copy; its tool files are updated, but Converted, Games
rem                            and a downloaded ffmpeg.exe are left alone
cd /d "%~dp0"
set LOG=%~dp0release.log
echo Building release... > "%LOG%"
call rebuild.bat >nul 2>&1 || (echo rebuild failed>> "%LOG%" & goto :fail)
dotnet build src\NetStub\FNA.NetStub.csproj -c Release -o tool\runtime >> "%LOG%" 2>&1 || goto :fail

set S=release\_stage\XbligPort
if exist release\_stage rmdir /s /q release\_stage
if exist release\_exe rmdir /s /q release\_exe
mkdir %S% %S%\runtime %S%\runtime\x64 %S%\runtime\x86 %S%\Games %S%\licenses

dotnet publish src\XbligPort\XbligPort.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o release\_exe >> "%LOG%" 2>&1 || goto :fail
copy /y release\_exe\XbligPort.exe %S%\ >nul || goto :fail
rmdir /s /q release\_exe

for %%f in (FNA.dll FNA.dll.config FNA.NetStub.dll XbligCompat.dll) do copy /y tool\runtime\%%f %S%\runtime\ >nul || goto :fail
copy /y tool\runtime\x64\*.dll %S%\runtime\x64\ >nul || goto :fail
copy /y tool\runtime\x86\*.dll %S%\runtime\x86\ >nul || goto :fail
rem Valve's Steamworks library is not ours to share: users add it themselves (see README.txt).
del /q %S%\runtime\x64\steam_api64.dll %S%\runtime\x86\steam_api64.dll 2>nul
if exist shaders xcopy /e /i /q /y shaders %S%\shaders >nul || goto :fail
copy /y packaging\README.txt %S%\ >nul || goto :fail
copy /y packaging\THIRD-PARTY.txt %S%\licenses\ >nul || goto :fail
copy /y deps\FNA\licenses\LICENSE %S%\licenses\FNA-LICENSE.txt >nul
copy /y deps\FNA\licenses\lzxdecoder.LICENSE %S%\licenses\FNA-lzxdecoder-LICENSE.txt >nul
copy /y deps\FNA\licenses\monoxna.LICENSE %S%\licenses\FNA-monoxna-LICENSE.txt >nul
copy /y deps\FNA.NetStub\LICENSE %S%\licenses\FNA.NetStub-LICENSE.txt >nul
echo Put Xbox 360 Indie Game packages in this folder, then run XbligPort.exe.> "%S%\Games\Put game packages here.txt"

if exist release\XbligPort.zip del /q release\XbligPort.zip
"%SystemRoot%\System32\tar.exe" -a -c -f release\XbligPort.zip -C release\_stage XbligPort >> "%LOG%" 2>&1 || goto :fail

rem Update the working copy's tool files only.
xcopy /e /i /q /y %S% release\XbligPort >nul || goto :fail
rmdir /s /q release\_stage
echo RELEASE_OK >> "%LOG%"
exit /b 0

:fail
echo RELEASE_FAILED >> "%LOG%"
type "%LOG%"
pause
exit /b 1
