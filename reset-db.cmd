@echo off
rem Drop ReemployDb and recreate it with demo data on next start
chcp 65001 > nul
cd /d %~dp0
set /p ok=Delete ReemployDb and all data? (y/N): 
if /i not "%ok%"=="y" exit /b
dotnet ef database drop --force --project src\Reemploy.Core --startup-project src\Reemploy.Web
echo Done. Run start.cmd to recreate the database with demo data.
pause
