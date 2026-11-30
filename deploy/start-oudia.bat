@echo off
cd /d "%~dp0"
set ASPNETCORE_ENVIRONMENT=Production
echo Starting Oudia Perfumes...
start "Oudia server (do not close)" /min PerfumeFactory.Api.exe
set /a tries=0
:wait
curl.exe -s -f -o nul http://localhost:5000/ && goto ready
set /a tries+=1
if %tries% geq 40 goto failed
timeout /t 1 /nobreak >nul
goto wait
:ready
start "" http://localhost:5000
exit /b 0
:failed
echo.
echo The app did not start within 40 seconds.
echo Open the minimized "Oudia server" window to see the error, or check appsettings.json.
pause
exit /b 1
