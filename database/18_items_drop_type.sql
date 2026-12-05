/* 18: removes dbo.Items.TypeLabel (the free-text type name the owner used to type per item).
   WHAT IT DELETES: that one column on dbo.Items and every value inside it (the type names typed on the items). Nothing else is touched:
   no other table, view, index, constraint or procedure in this database uses it. The app no longer reads or writes it.
   Safe to run twice: the second run finds nothing to drop and changes nothing.
   REAL DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. REAL DATABASE */
IF DB_NAME() <> N'PerfumeFactoryDb'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.Items is missing in this database.', 1;
IF EXISTS (SELECT 1 FROM sys.sql_modules WHERE definition LIKE N'%TypeLabel%')
    THROW 50000, N'STOPPED, nothing changed: a view or stored procedure in this database still mentions TypeLabel. Tell the developer before running this.', 1;
PRINT N'Running on database: ' + DB_NAME();
-- what is about to go, printed before the drop so the numbers are on the record
IF COL_LENGTH(N'dbo.Items', N'TypeLabel') IS NOT NULL
    EXEC(N'SELECT COUNT(*) AS Items, COUNT(TypeLabel) AS TypeNamesBeingRemoved FROM dbo.Items');
-- a default constraint on the column blocks DROP COLUMN: drop it first (none is expected)
DECLARE @dc NVARCHAR(MAX) = N'';
SELECT @dc = @dc + N'ALTER TABLE dbo.Items DROP CONSTRAINT ' + QUOTENAME(d.name) + N';'
FROM sys.default_constraints d
JOIN sys.columns c ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id
WHERE d.parent_object_id = OBJECT_ID(N'dbo.Items') AND c.name = N'TypeLabel';
IF @dc <> N'' EXEC sp_executesql @dc;
-- an index on the column blocks DROP COLUMN too: drop it first (none is expected)
DECLARE @ix NVARCHAR(MAX) = N'';
SELECT @ix = @ix + N'DROP INDEX ' + QUOTENAME(i.name) + N' ON dbo.Items;'
FROM sys.indexes i
JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE i.object_id = OBJECT_ID(N'dbo.Items') AND c.name = N'TypeLabel'
  AND i.is_primary_key = 0 AND i.is_unique_constraint = 0;
IF @ix <> N'' EXEC sp_executesql @ix;
-- the column itself, only when it is still there
IF COL_LENGTH(N'dbo.Items', N'TypeLabel') IS NOT NULL
    EXEC(N'ALTER TABLE dbo.Items DROP COLUMN TypeLabel');
IF COL_LENGTH(N'dbo.Items', N'TypeLabel') IS NULL
    PRINT N'18 done (dbo.Items.TypeLabel is gone; the items themselves and their stock, invoices and prices are untouched).';
ELSE
    PRINT N'18: the column is still there. Nothing was forced. Send this message to the developer.';
