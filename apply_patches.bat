@echo off
rem Copies XbligPort's changes to FNA and FNA.NetStub (src\FNAPatches) over the
rem downloaded sources in deps. setup.bat and rebuild.bat run this for you.
cd /d "%~dp0"
set P=src\FNAPatches
set F=deps\FNA\src
if not exist %F% (echo deps\FNA is missing - run setup.bat first. & exit /b 1)
copy /y %P%\Vector2.cs %F%\Vector2.cs >nul || exit /b 1
copy /y %P%\Vector3.cs %F%\Vector3.cs >nul || exit /b 1
copy /y %P%\Vector4.cs %F%\Vector4.cs >nul || exit /b 1
copy /y %P%\Matrix.cs %F%\Matrix.cs >nul || exit /b 1
copy /y %P%\ContentTypeReaderManager.cs %F%\Content\ContentTypeReaderManager.cs >nul || exit /b 1
copy /y %P%\DirectionalLight.cs %F%\Graphics\DirectionalLight.cs >nul || exit /b 1
copy /y %P%\OcclusionQuery.cs %F%\Graphics\OcclusionQuery.cs >nul || exit /b 1
copy /y %P%\NetStub_SignedInGamerCollection.cs deps\FNA.NetStub\src\GamerServices\SignedInGamerCollection.cs >nul || exit /b 1
exit /b 0
