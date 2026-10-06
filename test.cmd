@echo off
rem Run all tests (uses ReemployDb_Test / ReemployDb_WebTest on (localdb)\Reemploy)
chcp 65001 > nul
cd /d %~dp0
sqllocaldb start Reemploy > nul 2>&1
dotnet test tests\Reemploy.Tests
pause
