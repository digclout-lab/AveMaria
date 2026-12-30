@echo off
rem Готує файли випуску в теці release: release.cmd 1.2.3. Для модів потрібна змінна RUST_MANAGED
cd /d "%~dp0"
if "%~1"=="" (echo release.cmd 1.2.3 & exit /b 1)
dotnet test tests\AveMaria.Tests --nologo -v quiet || exit /b 1
node --test tests\web\cfg.test.mjs tests\web\i18n.test.mjs || exit /b 1
if exist release rmdir /s /q release
dotnet publish src\AveMaria.Panel -c Release -r win-x64 --self-contained -o release\out -p:Version=%~1 -p:DebugType=none --nologo -v quiet || exit /b 1
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; Compress-Archive release\out\* release\AveMaria-win-x64.zip" || exit /b 1
rmdir /s /q release\out
call mods\build.cmd || exit /b 1
copy /y mods\bin\*.dll release\ >nul || exit /b 1
echo OK: release\AveMaria-win-x64.zip, release\*.dll
