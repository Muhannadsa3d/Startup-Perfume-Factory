/* Login. Run once in SSMS on the existing PerfumeFactoryDb. It only adds a table, it does not touch your data. */
USE PerfumeFactoryDb;
GO
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Users (
        Id             INT IDENTITY(1,1) CONSTRAINT PK_Users PRIMARY KEY,
        Username       NVARCHAR(60)  NOT NULL CONSTRAINT UQ_Users_Username UNIQUE,
        PasswordHash   NVARCHAR(200) NOT NULL,
        FailedLogins   INT           NOT NULL CONSTRAINT DF_Users_Failed DEFAULT 0,
        LockedUntilUtc DATETIME2(0)  NULL,
        CreatedAtUtc   DATETIME2(0)  NOT NULL CONSTRAINT DF_Users_Created DEFAULT SYSUTCDATETIME()
    );
END
GO
