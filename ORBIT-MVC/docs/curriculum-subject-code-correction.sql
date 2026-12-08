/* ------------------------------------------------------------------------------------------------------------------
   Curriculum subject code correction:  'physcis'  ->  'physics'            (PREPARED, NOT APPLIED)

   Why: the Grade 9 Physics subject node was created with the misspelt code 'physcis'. The school subject catalog uses 'physics'.
   The AI engine filters books by the subject code stored on the curriculum node AND on the knowledge source, so both must change
   together, and so must every row that copies the code (teacher drafts, student learning sessions). The application already
   treats the two spellings as the same subject when it compares a curriculum subject with a school subject
   (Orbit.Web/Ai/Admin/CurriculumSubjectCodes.cs), so the page works before AND after this script runs.

   How to use:
     * It changes nothing by default: @Apply = 0 runs every step inside a transaction and ROLLS BACK, printing what it WOULD change.
     * Run it first on a copy / isolated catalog. Run it against ORBIT_Development only after the owner approves in writing.
     * Set @Apply = 1 to COMMIT. Take a backup first (the script deletes nothing, but it does update rows).

   What it changes (each is an UPDATE of an existing row; nothing is deleted or inserted):
     1. ai.CurriculumNodes.Code      the Subject node(s) whose code is the wrong spelling (and NameEn when it repeats the wrong spelling)
     2. ai.KnowledgeSources.Subject  the sources that carry the same wrong code (retrieval filter value)
     3. ai.TeacherStudioDrafts.SubjectCode   copies of the code in teachers' private drafts (a draft is opened only when it matches the node)
     4. ai.LearningSessions.SubjectCode      the same for student learning sessions
     5. ai.StoreRevision             bumped once, so in-memory search indexes rebuild
   It refuses to run (THROW) when a Subject with the correct code already exists under the same grade, because the two would have to
   be merged by a person.
   ------------------------------------------------------------------------------------------------------------------ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;   -- needed for the filtered indexes on these tables
SET XACT_ABORT ON;

DECLARE @Wrong varchar(40) = 'physcis', @Right varchar(40) = 'physics';
DECLARE @Apply bit = 0;   -- 0 = dry run (rolls back). Set to 1 only after approval.

IF DB_NAME() = N'ORBIT_Development' AND @Apply = 1
    PRINT 'WARNING: applying to ORBIT_Development.';

-- 1. Preflight: what depends on the wrong code today.
SELECT 'CurriculumNodes (Subject)' AS Dependent, COUNT(*) AS Rows_ FROM ai.CurriculumNodes WHERE Kind = 'Subject' AND Code = @Wrong
UNION ALL SELECT 'KnowledgeSources', COUNT(*) FROM ai.KnowledgeSources WHERE Subject = @Wrong
UNION ALL SELECT 'TeacherStudioDrafts', COUNT(*) FROM ai.TeacherStudioDrafts WHERE SubjectCode = @Wrong
UNION ALL SELECT 'LearningSessions', COUNT(*) FROM ai.LearningSessions WHERE SubjectCode = @Wrong;

-- A clash would break the unique (ParentId, Code) rule and would silently mix two subjects.
IF EXISTS (SELECT 1 FROM ai.CurriculumNodes wrong
           JOIN ai.CurriculumNodes right_ ON right_.ParentId = wrong.ParentId AND right_.Code = @Right
           WHERE wrong.Kind = 'Subject' AND wrong.Code = @Wrong)
    THROW 51000, 'A Subject with the correct code already exists under the same grade. Merge them by hand first.', 1;

BEGIN TRANSACTION;

DECLARE @Nodes int, @Names int, @Sources int, @Drafts int, @Sessions int;

UPDATE ai.CurriculumNodes SET NameEn = N'Physics', UpdatedAt = SYSDATETIMEOFFSET()
 WHERE Kind = 'Subject' AND Code = @Wrong AND NameEn = @Wrong;          -- the English name repeated the typo
SET @Names = @@ROWCOUNT;

UPDATE ai.CurriculumNodes SET Code = @Right, UpdatedAt = SYSDATETIMEOFFSET()
 WHERE Kind = 'Subject' AND Code = @Wrong;
SET @Nodes = @@ROWCOUNT;

UPDATE ai.KnowledgeSources SET Subject = @Right, UpdatedAt = SYSDATETIMEOFFSET() WHERE Subject = @Wrong;
SET @Sources = @@ROWCOUNT;

UPDATE ai.TeacherStudioDrafts SET SubjectCode = @Right WHERE SubjectCode = @Wrong;
SET @Drafts = @@ROWCOUNT;

UPDATE ai.LearningSessions SET SubjectCode = @Right WHERE SubjectCode = @Wrong;
SET @Sessions = @@ROWCOUNT;

IF @Nodes + @Sources > 0 UPDATE ai.StoreRevision SET Revision = Revision + 1;

-- 2. Verification inside the transaction: nothing may still carry the wrong code, and every source must still match its subject node.
SELECT @Nodes AS NodesChanged, @Names AS NamesChanged, @Sources AS SourcesChanged, @Drafts AS DraftsChanged, @Sessions AS SessionsChanged;

IF EXISTS (SELECT 1 FROM ai.CurriculumNodes WHERE Kind = 'Subject' AND Code = @Wrong)
   OR EXISTS (SELECT 1 FROM ai.KnowledgeSources WHERE Subject = @Wrong)
   OR EXISTS (SELECT 1 FROM ai.TeacherStudioDrafts WHERE SubjectCode = @Wrong)
   OR EXISTS (SELECT 1 FROM ai.LearningSessions WHERE SubjectCode = @Wrong)
    THROW 51001, 'Some rows still carry the wrong code. Nothing was changed.', 1;

-- A national source attached under a Subject node must carry exactly that node's code, or retrieval would find nothing.
IF EXISTS (SELECT 1 FROM ai.KnowledgeSources s
           JOIN ai.CurriculumNodes n ON n.Id = s.CurriculumNodeId AND n.Kind = 'Subject'
           WHERE s.Scope IN ('Curriculum', 'TeacherOnly') AND s.Subject <> n.Code)
    THROW 51002, 'A source no longer matches the code of the subject node it is attached to. Nothing was changed.', 1;

IF @Apply = 1
BEGIN
    COMMIT TRANSACTION;
    PRINT 'Committed.';
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    PRINT 'Dry run: everything above was rolled back. Set @Apply = 1 to commit after approval.';
END
