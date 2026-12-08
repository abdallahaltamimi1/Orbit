-- Individually proves every constraint of ai.CurriculumExtractions by trying to break it (and by checking that a valid row is accepted).
-- Run it ONLY against an isolated or rehearsal catalog, never ORBIT_Development:
--   sqlcmd -S <instance> -d <catalog> -E -C -b -I -i tests/sql/curriculum-extraction-constraints.sql
-- Every case runs inside one outer transaction that is always rolled back, so the catalog is unchanged afterwards.
-- Why this script exists: DBCC CHECKCONSTRAINTS cannot check this table (see docs/curriculum-extraction.md, section 9), so each
-- constraint is proven here by behaviour instead.
SET NOCOUNT ON;
IF DB_NAME() = N'ORBIT_Development' THROW 51000, 'Refusing to run against ORBIT_Development.', 1;

DECLARE @source varchar(64) = (SELECT TOP (1) Id FROM ai.KnowledgeSources ORDER BY Id);
DECLARE @node uniqueidentifier = (SELECT TOP (1) Id FROM ai.CurriculumNodes ORDER BY Id);
DECLARE @user uniqueidentifier = (SELECT TOP (1) Id FROM dbo.AspNetUsers ORDER BY Id);
IF @source IS NULL OR @node IS NULL OR @user IS NULL THROW 51001, 'The catalog needs one knowledge source, one curriculum node and one user.', 1;

CREATE TABLE #result (Id int IDENTITY, Name nvarchar(120), Expected varchar(8), Actual varchar(8), Detail nvarchar(300));

-- One case = one insert. @expect is 'accept' or 'reject'. Every case is undone by its own savepoint.
DECLARE @cases TABLE (Name nvarchar(120), Expect varchar(6), SourceId varchar(64), SourceVersion int, SubjectNodeId uniqueidentifier,
  Status varchar(10), Method varchar(8), JsonLength int, CreatedBy uniqueidentifier);
INSERT @cases VALUES
  (N'valid draft (Model)',                     'accept', @source, 9001, @node, 'Draft',     'Model',  10,     @user),
  (N'valid draft (Parser)',                    'accept', @source, 9002, @node, 'Draft',     'Parser', 10,     @user),
  (N'valid published',                         'accept', @source, 9003, @node, 'Published', 'Model',  10,     @user),
  (N'valid discarded',                         'accept', @source, 9004, @node, 'Discarded', 'Model',  10,     @user),
  (N'CK_Status: unknown status',               'reject', @source, 9005, @node, 'Approved',  'Model',  10,     @user),
  (N'CK_Status: lower case is not a status',   'reject', @source, 9006, @node, 'draft',     'Model',  10,     @user),
  (N'CK_Method: unknown method',               'reject', @source, 9007, @node, 'Draft',     'Manual', 10,     @user),
  (N'CK_JsonSize: exactly the limit (262144 bytes)', 'accept', @source, 9008, @node, 'Draft', 'Model', 131072, @user),
  (N'CK_JsonSize: one character over the limit', 'reject', @source, 9009, @node, 'Draft',  'Model',  131073, @user),
  (N'FK SourceId: no such knowledge source',   'reject', 'no-such-source', 9010, @node, 'Draft', 'Model', 10, @user),
  (N'FK SubjectNodeId: no such node',          'reject', @source, 9011, NEWID(), 'Draft',   'Model',  10,     @user),
  (N'FK CreatedByUserId: no such user',        'reject', @source, 9012, @node, 'Draft',     'Model',  10,     NEWID());

DECLARE @name nvarchar(120), @expect varchar(6), @sid varchar(64), @ver int, @nid uniqueidentifier, @status varchar(10),
  @method varchar(8), @len int, @by uniqueidentifier, @actual varchar(8), @detail nvarchar(300);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT Name, Expect, SourceId, SourceVersion, SubjectNodeId, Status, Method, JsonLength, CreatedBy FROM @cases;
OPEN c; FETCH NEXT FROM c INTO @name, @expect, @sid, @ver, @nid, @status, @method, @len, @by;
WHILE @@FETCH_STATUS = 0
BEGIN
  SET @actual = 'accept'; SET @detail = N'';
  BEGIN TRY
    BEGIN TRANSACTION;
    -- JsonLength counts characters; nvarchar is two bytes each, so 131072 characters = 262144 bytes = the exact limit.
    INSERT ai.CurriculumExtractions (Id, SourceId, SourceVersion, SubjectNodeId, Status, Method, DraftJson, CreatedByUserId, CreatedAt, UpdatedAt)
    VALUES (NEWID(), @sid, @ver, @nid, @status, @method, REPLICATE(CAST(N'x' AS nvarchar(max)), @len), @by, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
  END TRY
  BEGIN CATCH
    SET @actual = 'reject'; SET @detail = LEFT(ERROR_MESSAGE(), 300);
  END CATCH;
  IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
  INSERT #result (Name, Expected, Actual, Detail) VALUES (@name, @expect, @actual, @detail);
  FETCH NEXT FROM c INTO @name, @expect, @sid, @ver, @nid, @status, @method, @len, @by;
END
CLOSE c; DEALLOCATE c;

-- The filtered unique index: one open draft per source version, but any number of published or discarded rows.
DECLARE @unique1 varchar(8) = 'accept', @unique2 varchar(8) = 'accept', @unique3 varchar(8) = 'accept', @d nvarchar(300) = N'';
BEGIN TRY
  BEGIN TRANSACTION;
  INSERT ai.CurriculumExtractions (Id, SourceId, SourceVersion, SubjectNodeId, Status, Method, DraftJson, CreatedByUserId, CreatedAt, UpdatedAt)
  VALUES (NEWID(), @source, 9100, @node, 'Draft', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
  BEGIN TRY
    INSERT ai.CurriculumExtractions (Id, SourceId, SourceVersion, SubjectNodeId, Status, Method, DraftJson, CreatedByUserId, CreatedAt, UpdatedAt)
    VALUES (NEWID(), @source, 9100, @node, 'Draft', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
  END TRY
  BEGIN CATCH SET @unique1 = 'reject'; SET @d = LEFT(ERROR_MESSAGE(), 300); END CATCH;
  BEGIN TRY
    INSERT ai.CurriculumExtractions (Id, SourceId, SourceVersion, SubjectNodeId, Status, Method, DraftJson, CreatedByUserId, CreatedAt, UpdatedAt)
    VALUES (NEWID(), @source, 9100, @node, 'Published', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
           (NEWID(), @source, 9100, @node, 'Discarded', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
           (NEWID(), @source, 9100, @node, 'Discarded', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
  END TRY
  BEGIN CATCH SET @unique2 = 'reject'; END CATCH;
  BEGIN TRY
    INSERT ai.CurriculumExtractions (Id, SourceId, SourceVersion, SubjectNodeId, Status, Method, DraftJson, CreatedByUserId, CreatedAt, UpdatedAt)
    VALUES (NEWID(), @source, 9101, @node, 'Draft', 'Model', N'{}', @user, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
  END TRY
  BEGIN CATCH SET @unique3 = 'reject'; END CATCH;
END TRY
BEGIN CATCH
  INSERT #result (Name, Expected, Actual, Detail) VALUES (N'IX unique: setup', 'accept', 'error', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
-- Recorded after the rollback: rows written to a temp table inside a transaction would be undone with it.
INSERT #result (Name, Expected, Actual, Detail) VALUES
  (N'IX unique: second Draft for the same source version', 'reject', @unique1, @d),
  (N'IX unique: Published and Discarded rows may repeat beside the Draft', 'accept', @unique2, N''),
  (N'IX unique: a Draft for another source version', 'accept', @unique3, N'');

SELECT CASE WHEN Expected = Actual THEN 'PASS' ELSE 'FAIL' END AS Outcome, Name, Expected, Actual, LEFT(Detail, 110) AS Detail FROM #result ORDER BY Id;
SELECT SUM(CASE WHEN Expected = Actual THEN 1 ELSE 0 END) AS Passed, SUM(CASE WHEN Expected <> Actual THEN 1 ELSE 0 END) AS Failed FROM #result;
SELECT COUNT(*) AS RowsLeftBehind FROM ai.CurriculumExtractions WHERE SourceVersion >= 9000 AND SourceVersion < 9200;
SELECT name AS Constraint_, is_disabled, is_not_trusted FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('ai.CurriculumExtractions')
UNION ALL SELECT name, is_disabled, is_not_trusted FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('ai.CurriculumExtractions');
DROP TABLE #result;
