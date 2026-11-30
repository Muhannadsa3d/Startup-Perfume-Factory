/* 10: payments on invoices. Adds CancelledAt, CancelReason to dbo.Payments (NULL for existing rows) and PaidBasisConfirmed (0 for every existing invoice = payment position not confirmed) to dbo.Invoices.
   A payment record is never deleted: cancelling sets CancelledAt (a correction of the record, not a refund).
   Safe to run twice. No existing row is changed. TEST COPY ONLY */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. If the selected database is not exactly PerfumeFactoryDb_TEST, this stops the script
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   TEST COPY ONLY */
IF DB_NAME() <> N'PerfumeFactoryDb_TEST'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb_TEST. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Payments', N'U') IS NULL OR OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF COL_LENGTH(N'dbo.Payments', N'CancelledAt') IS NULL
    ALTER TABLE dbo.Payments ADD CancelledAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.Payments', N'CancelReason') IS NULL
    ALTER TABLE dbo.Payments ADD CancelReason NVARCHAR(300) NULL;
IF COL_LENGTH(N'dbo.Invoices', N'PaidBasisConfirmed') IS NULL
    ALTER TABLE dbo.Invoices ADD PaidBasisConfirmed BIT NOT NULL CONSTRAINT DF_Invoices_PaidBasisConfirmed DEFAULT 0;
-- dynamic SQL: the columns do not exist yet when SQL Server compiles this batch
EXEC(N'SELECT (SELECT COUNT(*) FROM dbo.Invoices) AS Invoices, (SELECT COUNT(*) FROM dbo.Invoices WHERE PaidBasisConfirmed = 1) AS Confirmed, (SELECT COUNT(*) FROM dbo.Payments) AS Payments, (SELECT COUNT(*) FROM dbo.Payments WHERE CancelledAt IS NULL) AS ActivePayments');
PRINT N'10 done (payment columns present, existing rows unchanged: all old invoices stay "not confirmed").';
