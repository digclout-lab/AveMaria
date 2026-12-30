@echo off
setlocal
rem Збирає всі моди в теку mods\bin: build.cmd "C:\server\RustDedicated_Data\Managed"
rem Один мод: build.cmd "C:\server\RustDedicated_Data\Managed" Kits
cd /d "%~dp0"
if not "%~1"=="" set "RUST_MANAGED=%~1"
if not exist "%RUST_MANAGED%\Assembly-CSharp.dll" (echo build.cmd "C:\server\RustDedicated_Data\Managed" & exit /b 1)
if exist bin rmdir /s /q bin
for /d %%m in (*) do if exist "%%m\%%m.csproj" if not "%%m"=="ModTests" if "%~2"=="" (call :build %%m || exit /b 1) else if /i "%~2"=="%%m" (call :build %%m || exit /b 1)
exit /b 0

:build
dotnet build "%1\%1.csproj" -c Release -o "%TEMP%\avemaria-mods\%1" -p:BaseIntermediateOutputPath="%TEMP%\avemaria-mods\obj\%1/" --nologo -v quiet -clp:ErrorsOnly || exit /b 1
if not exist bin mkdir bin
copy /y "%TEMP%\avemaria-mods\%1\%1.dll" bin\ >nul || exit /b 1
echo OK: %1
exit /b 0
