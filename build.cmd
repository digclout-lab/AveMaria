@echo off
rem Збирає панель із вихідного коду в теку dist. Потрібен .NET 11 SDK.
cd /d "%~dp0"
dotnet publish src\RustServerManager.Panel -c Release -o dist --nologo -v quiet || (pause & exit /b 1)
