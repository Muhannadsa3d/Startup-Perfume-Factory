/* 06: widens InvoiceLines.UnitPrice from DECIMAL(18,4) to DECIMAL(18,8) so a price per kilo converts to a price per gram
   without changing totals. TEST COPY ONLY
   TAKE A BACKUP FIRST. One transaction: preflight checks, before/after comparison of every row, any difference or error = full ROLLBACK.
   Not yet run on a real SQL Server by the author. Safe to run twice. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. If the selected database is not exactly PerfumeFactoryDb_TEST, this stops the script
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   TEST COPY ONLY */
IF DB_NAME() <> N'PerfumeFactoryDb_TEST'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb_TEST. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.InvoiceLines', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
BEGIN TRY
    IF COLUMNPROPERTY(OBJECT_ID(N'dbo.InvoiceLines'), N'UnitPrice', N'Scale') = 8
    BEGIN
        PRINT N'Already DECIMAL(18,8). Nothing to do.';
        RETURN;
    END
    BEGIN TRAN;
    IF EXISTS (SELECT 1 FROM dbo.InvoiceLines WITH (TABLOCKX) WHERE UnitPrice >= 10000000000)
        THROW 50001, N'A UnitPrice is 10,000,000,000 or more. Stopped, nothing changed.', 1;
    /* Schema-bound references to InvoiceLines that are EXPECTED and handled below: (a) the table's own computed column LineTotal,
       which this script drops and re-creates; (b) the two CHECK constraints of this table, CK_InvoiceLines_Qty (not touched)
       and CK_InvoiceLines_Price (dropped and re-created). Anything else (view, function, other constraint, other table) stops the script. */
    IF EXISTS (SELECT 1 FROM sys.sql_expression_dependencies d
               WHERE d.referenced_id = OBJECT_ID(N'dbo.InvoiceLines') AND d.is_schema_bound_reference = 1
                 AND NOT (
                       (d.referencing_id = d.referenced_id AND COL_NAME(d.referencing_id, d.referencing_minor_id) = N'LineTotal')
                    OR (d.referencing_id IN (SELECT cc.object_id FROM sys.check_constraints cc
                                             WHERE cc.parent_object_id = OBJECT_ID(N'dbo.InvoiceLines')
                                               AND cc.name IN (N'CK_InvoiceLines_Qty', N'CK_InvoiceLines_Price'))))
              )
        THROW 50002, N'An unexpected object is schema-bound to InvoiceLines. Stopped, nothing changed.', 1;
    IF EXISTS (SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
               JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
               WHERE i.object_id = OBJECT_ID(N'dbo.InvoiceLines') AND c.name IN (N'LineTotal', N'UnitPrice') AND i.is_primary_key = 0)
        THROW 50003, N'An index uses UnitPrice or LineTotal. Stopped, nothing changed.', 1;

    SELECT Id, UnitPrice, LineTotal INTO #before FROM dbo.InvoiceLines;

    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_InvoiceLines_Price' AND parent_object_id = OBJECT_ID(N'dbo.InvoiceLines'))
        ALTER TABLE dbo.InvoiceLines DROP CONSTRAINT CK_InvoiceLines_Price;
    ALTER TABLE dbo.InvoiceLines DROP COLUMN LineTotal;
    ALTER TABLE dbo.InvoiceLines ALTER COLUMN UnitPrice DECIMAL(18,8) NOT NULL;
    ALTER TABLE dbo.InvoiceLines ADD LineTotal AS (CONVERT(DECIMAL(18,2), Quantity * UnitPrice)) PERSISTED;
    ALTER TABLE dbo.InvoiceLines WITH CHECK ADD CONSTRAINT CK_InvoiceLines_Price CHECK (UnitPrice >= 0);

    DECLARE @bad INT;
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM #before b FULL JOIN dbo.InvoiceLines a ON a.Id = b.Id
        WHERE a.Id IS NULL OR b.Id IS NULL OR a.UnitPrice <> b.UnitPrice OR a.LineTotal <> b.LineTotal', N'@n INT OUTPUT', @n = @bad OUTPUT;
    IF @bad <> 0 THROW 50004, N'Values changed after the rebuild. Rolled back, nothing changed.', 1;

    COMMIT;
    PRINT N'Done. UnitPrice is now DECIMAL(18,8); all rows and totals verified identical.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    DECLARE @m NVARCHAR(2000) = ERROR_MESSAGE();
    RAISERROR(N'06 failed and was rolled back: %s', 16, 1, @m);
END CATCH

