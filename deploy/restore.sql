/* WARNING: THIS REPLACES THE WHOLE CURRENT DATABASE WITH THE BACKUP.
   Everything entered after the backup date is lost. Stop the app first.
   Take a fresh backup of the current database before you run this if you might need it.
   Replace the file path below with the .bak you want, then run in SSMS. */
USE master;
ALTER DATABASE PerfumeFactoryDb SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE PerfumeFactoryDb FROM DISK = N'D:\OudiaBackups\PerfumeFactoryDb_YYYY-MM-DD_HHmm.bak' WITH REPLACE;
ALTER DATABASE PerfumeFactoryDb SET MULTI_USER;
