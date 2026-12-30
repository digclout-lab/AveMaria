@echo off
rem Run the built exe, not "dotnet run": closing "dotnet run" would also kill the Rust servers.
cd /d "%~dp0"
if not exist dist\AveMaria.exe call build.cmd || exit /b 1
start "" "%~dp0dist\AveMaria.exe" --DataDir "%~dp0data"
