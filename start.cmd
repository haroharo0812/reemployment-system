@echo off
rem Reemployment system: start web app (http://localhost:5300)
chcp 65001 > nul
cd /d %~dp0
sqllocaldb start Reemploy > nul 2>&1
if errorlevel 1 sqllocaldb create Reemploy -s
start "" http://localhost:5300/Account/Login
dotnet run --project src\Reemploy.Web --launch-profile http
