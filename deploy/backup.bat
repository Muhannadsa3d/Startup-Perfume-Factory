@echo off
rem Backs up PerfumeFactoryDb with sqlcmd. Change BACKUP_DIR if you have no D: drive.
rem If the server is not "localhost" (for example .\SQLEXPRESS), change the -S value below.
set BACKUP_DIR=D:\OudiaBackups
if not exist "%BACKUP_DIR%" mkdir "%BACKUP_DIR%"
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyy-MM-dd_HHmm"') do set STAMP=%%i
sqlcmd -S localhost -E -b -Q "BACKUP DATABASE PerfumeFactoryDb TO DISK = N'%BACKUP_DIR%\PerfumeFactoryDb_%STAMP%.bak' WITH INIT, CHECKSUM"
if errorlevel 1 (
  echo BACKUP FAILED. Is sqlcmd installed, and is the server name right?
  pause
  exit /b 1
)
echo Backup done: %BACKUP_DIR%\PerfumeFactoryDb_%STAMP%.bak
