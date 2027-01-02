@echo off
rem Збирає панель із вихідного коду в теку dist. Потрібен .NET 11 SDK.
cd /d "%~dp0"
rem .NET кладемо всередину, як у випуску: після оновлення з GitHub у dist лежить його копія, і збірка без неї не запускається.
dotnet publish src\RustServerManager.Panel -c Release -r win-x64 --self-contained -o dist --nologo -v quiet || (pause & exit /b 1)
