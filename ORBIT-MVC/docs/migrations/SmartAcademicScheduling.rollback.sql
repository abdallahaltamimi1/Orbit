BEGIN TRANSACTION;
IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingPlans];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingRequirements];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingRules];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingTeachers];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingTeacherSubjects];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingWeeks];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[TimetableCellResources];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DROP TABLE [dbo].[SchedulingResources];
END;

IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    DELETE FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling';
END;

COMMIT;
GO

