/* 13: adds the audit trail: new table dbo.AuditLog. One row per create, edit, delete, hide or cancel: when (UTC), who, what, which record, and the old values as JSON.
   Creates one new table and one index. No existing table or row is changed. Safe to run twice. HOSTING DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. It stops the script on a system database, on the factory/test databases, and on a database that has no Oudia tables
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   HOSTING DATABASE */
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR Oudia database at the host.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this copy is for the hosting database. Use 13_audit_log.sql for PerfumeFactoryDb.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: the Oudia tables are missing in this database. Select the database where you ran the clean setup.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF OBJECT_ID(N'dbo.AuditLog', N'U') IS NULL
    CREATE TABLE dbo.AuditLog
    (
        Id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
        AtUtc     DATETIME2(0) NOT NULL CONSTRAINT DF_AuditLog_AtUtc DEFAULT SYSUTCDATETIME(),
        Username  NVARCHAR(60)  NOT NULL,
        Action    NVARCHAR(30)  NOT NULL,
        Entity    NVARCHAR(30)  NOT NULL,
        EntityId  BIGINT NULL,
        Note      NVARCHAR(300) NULL,
        OldValues NVARCHAR(MAX) NULL
    );
-- dynamic SQL: the table may not exist yet when SQL Server compiles this batch
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLog_AtUtc' AND object_id = OBJECT_ID(N'dbo.AuditLog'))
    EXEC(N'CREATE INDEX IX_AuditLog_AtUtc ON dbo.AuditLog (AtUtc)');
EXEC(N'SELECT (SELECT COUNT(*) FROM dbo.AuditLog) AS AuditRows, (SELECT COUNT(*) FROM dbo.Items) AS Items, (SELECT COUNT(*) FROM dbo.Invoices) AS Invoices');
PRINT N'13 done (dbo.AuditLog present and empty on first run, nothing else changed).';
