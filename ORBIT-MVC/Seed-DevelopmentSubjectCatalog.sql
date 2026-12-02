:ON ERROR EXIT
SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'ORBIT_Development'
    THROW 51000, 'Seed requires ORBIT_Development.', 1;

-- Values and bilingual labels from the original teacher registration selector.
BEGIN TRANSACTION;
INSERT dbo.SubjectCatalog (Code, NormalizedCode, NameEn, NameAr)
SELECT seed.Code, UPPER(seed.Code), seed.NameEn, seed.NameAr
FROM (VALUES
    (N'physics', N'Physics', N'فيزياء'),
    (N'math', N'Math', N'رياضيات'),
    (N'arabic', N'Arabic', N'عربي'),
    (N'english', N'English', N'إنجليزي'),
    (N'biology', N'Biology', N'أحياء'),
    (N'chemistry', N'Chemistry', N'كيمياء')
) AS seed(Code, NameEn, NameAr)
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.SubjectCatalog WITH (UPDLOCK, HOLDLOCK)
    WHERE NormalizedCode = UPPER(seed.Code)
);
SELECT @@ROWCOUNT AS InsertedSubjects;
COMMIT;
