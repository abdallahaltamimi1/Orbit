BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingPlans] (
        [Id] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [AcademicYearId] uniqueidentifier NOT NULL,
        [Kind] varchar(16) NOT NULL,
        [Status] varchar(16) NOT NULL,
        [ContentJson] nvarchar(max) NOT NULL,
        [CreatedById] uniqueidentifier NOT NULL,
        [CreatedAt] datetime2(3) NOT NULL,
        [DecidedById] uniqueidentifier NULL,
        [DecidedAt] datetime2(3) NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_SchedulingPlans] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_SchedulingPlans_Json] CHECK (ISJSON([ContentJson]) = 1),
        CONSTRAINT [CK_SchedulingPlans_Kind] CHECK ([Kind] IN ('Assignments', 'Timetable')),
        CONSTRAINT [CK_SchedulingPlans_Status] CHECK ([Status] IN ('Draft', 'Applied', 'Published', 'Discarded')),
        CONSTRAINT [FK_SchedulingPlans_AcademicYears_SchoolId_AcademicYearId] FOREIGN KEY ([SchoolId], [AcademicYearId]) REFERENCES [dbo].[AcademicYears] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingPlans_AspNetUsers_CreatedById] FOREIGN KEY ([CreatedById]) REFERENCES [dbo].[AspNetUsers] ([Id]),
        CONSTRAINT [FK_SchedulingPlans_AspNetUsers_DecidedById] FOREIGN KEY ([DecidedById]) REFERENCES [dbo].[AspNetUsers] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingResources] (
        [Id] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [Name] nvarchar(80) NOT NULL,
        [Capacity] tinyint NOT NULL,
        CONSTRAINT [PK_SchedulingResources] PRIMARY KEY ([Id]),
        CONSTRAINT [AK_SchedulingResources_SchoolId_Id] UNIQUE ([SchoolId], [Id]),
        CONSTRAINT [CK_SchedulingResources_Capacity] CHECK ([Capacity] BETWEEN 1 AND 20),
        CONSTRAINT [FK_SchedulingResources_Schools_SchoolId] FOREIGN KEY ([SchoolId]) REFERENCES [dbo].[Schools] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingRules] (
        [Id] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [AcademicYearId] uniqueidentifier NOT NULL,
        [Kind] varchar(24) NOT NULL,
        [Required] bit NOT NULL,
        [Target] varchar(24) NOT NULL,
        [TargetId] uniqueidentifier NULL,
        [Second] varchar(24) NULL,
        [SecondId] uniqueidentifier NULL,
        [Days] tinyint NOT NULL,
        [Periods] tinyint NOT NULL,
        [Count] tinyint NULL,
        [Note] nvarchar(500) NULL,
        [CreatedById] uniqueidentifier NOT NULL,
        [CreatedAt] datetime2(3) NOT NULL,
        CONSTRAINT [PK_SchedulingRules] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_SchedulingRules_Bits] CHECK ([Days] <= 31 AND [Periods] <= 127),
        CONSTRAINT [FK_SchedulingRules_AcademicYears_SchoolId_AcademicYearId] FOREIGN KEY ([SchoolId], [AcademicYearId]) REFERENCES [dbo].[AcademicYears] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingRules_AspNetUsers_CreatedById] FOREIGN KEY ([CreatedById]) REFERENCES [dbo].[AspNetUsers] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingTeachers] (
        [SchoolId] uniqueidentifier NOT NULL,
        [AcademicYearId] uniqueidentifier NOT NULL,
        [SchoolTeacherId] uniqueidentifier NOT NULL,
        [MaxPerWeek] tinyint NULL,
        [MaxPerDay] tinyint NULL,
        [UnavailablePeriods] bigint NOT NULL,
        CONSTRAINT [PK_SchedulingTeachers] PRIMARY KEY ([SchoolId], [AcademicYearId], [SchoolTeacherId]),
        CONSTRAINT [CK_SchedulingTeachers_Day] CHECK ([MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7),
        CONSTRAINT [CK_SchedulingTeachers_Unavailable] CHECK ([UnavailablePeriods] BETWEEN 0 AND 34359738367),
        CONSTRAINT [CK_SchedulingTeachers_Week] CHECK ([MaxPerWeek] IS NULL OR [MaxPerWeek] BETWEEN 1 AND 35),
        CONSTRAINT [FK_SchedulingTeachers_AcademicYears_SchoolId_AcademicYearId] FOREIGN KEY ([SchoolId], [AcademicYearId]) REFERENCES [dbo].[AcademicYears] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingTeachers_SchoolTeachers_SchoolId_SchoolTeacherId] FOREIGN KEY ([SchoolId], [SchoolTeacherId]) REFERENCES [dbo].[SchoolTeachers] ([SchoolId], [Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingTeacherSubjects] (
        [SchoolId] uniqueidentifier NOT NULL,
        [SchoolTeacherId] uniqueidentifier NOT NULL,
        [SubjectId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_SchedulingTeacherSubjects] PRIMARY KEY ([SchoolId], [SchoolTeacherId], [SubjectId]),
        CONSTRAINT [FK_SchedulingTeacherSubjects_SchoolSubjects_SchoolId_SubjectId] FOREIGN KEY ([SchoolId], [SubjectId]) REFERENCES [dbo].[SchoolSubjects] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingTeacherSubjects_SchoolTeachers_SchoolId_SchoolTeacherId] FOREIGN KEY ([SchoolId], [SchoolTeacherId]) REFERENCES [dbo].[SchoolTeachers] ([SchoolId], [Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingWeeks] (
        [SchoolId] uniqueidentifier NOT NULL,
        [AcademicYearId] uniqueidentifier NOT NULL,
        [PeriodsPerDay] char(5) NOT NULL,
        [BlockedPeriods] bigint NOT NULL,
        [BreakAfter] tinyint NULL,
        [UpdatedAt] datetime2(3) NOT NULL,
        CONSTRAINT [PK_SchedulingWeeks] PRIMARY KEY ([SchoolId], [AcademicYearId]),
        CONSTRAINT [CK_SchedulingWeeks_Blocked] CHECK ([BlockedPeriods] BETWEEN 0 AND 34359738367),
        CONSTRAINT [CK_SchedulingWeeks_Break] CHECK ([BreakAfter] IS NULL OR [BreakAfter] BETWEEN 1 AND 6),
        CONSTRAINT [CK_SchedulingWeeks_Days] CHECK ([PeriodsPerDay] LIKE '[0-7][0-7][0-7][0-7][0-7]'),
        CONSTRAINT [FK_SchedulingWeeks_AcademicYears_SchoolId_AcademicYearId] FOREIGN KEY ([SchoolId], [AcademicYearId]) REFERENCES [dbo].[AcademicYears] ([SchoolId], [Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[SchedulingRequirements] (
        [Id] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [AcademicYearId] uniqueidentifier NOT NULL,
        [GradeId] uniqueidentifier NOT NULL,
        [SectionId] uniqueidentifier NULL,
        [SubjectId] uniqueidentifier NOT NULL,
        [Periods] tinyint NOT NULL,
        [MaxPerDay] tinyint NULL,
        [ResourceId] uniqueidentifier NULL,
        [ResourcePeriods] tinyint NOT NULL,
        CONSTRAINT [PK_SchedulingRequirements] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_SchedulingRequirements_MaxPerDay] CHECK ([MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7),
        CONSTRAINT [CK_SchedulingRequirements_Periods] CHECK ([Periods] BETWEEN 0 AND 35),
        CONSTRAINT [CK_SchedulingRequirements_Resource] CHECK (([ResourceId] IS NULL AND [ResourcePeriods] = 0) OR ([ResourceId] IS NOT NULL AND [ResourcePeriods] BETWEEN 1 AND [Periods])),
        CONSTRAINT [FK_SchedulingRequirements_AcademicYears_SchoolId_AcademicYearId] FOREIGN KEY ([SchoolId], [AcademicYearId]) REFERENCES [dbo].[AcademicYears] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingRequirements_Grades_SchoolId_GradeId] FOREIGN KEY ([SchoolId], [GradeId]) REFERENCES [dbo].[Grades] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingRequirements_SchedulingResources_SchoolId_ResourceId] FOREIGN KEY ([SchoolId], [ResourceId]) REFERENCES [dbo].[SchedulingResources] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingRequirements_SchoolSubjects_SchoolId_SubjectId] FOREIGN KEY ([SchoolId], [SubjectId]) REFERENCES [dbo].[SchoolSubjects] ([SchoolId], [Id]),
        CONSTRAINT [FK_SchedulingRequirements_Sections_SchoolId_AcademicYearId_SectionId] FOREIGN KEY ([SchoolId], [AcademicYearId], [SectionId]) REFERENCES [dbo].[Sections] ([SchoolId], [AcademicYearId], [Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE TABLE [dbo].[TimetableCellResources] (
        [CellId] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [ResourceId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_TimetableCellResources] PRIMARY KEY ([CellId]),
        CONSTRAINT [FK_TimetableCellResources_SchedulingResources_SchoolId_ResourceId] FOREIGN KEY ([SchoolId], [ResourceId]) REFERENCES [dbo].[SchedulingResources] ([SchoolId], [Id]),
        CONSTRAINT [FK_TimetableCellResources_TimetableCells_CellId] FOREIGN KEY ([CellId]) REFERENCES [dbo].[TimetableCells] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingPlans_CreatedById] ON [dbo].[SchedulingPlans] ([CreatedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingPlans_DecidedById] ON [dbo].[SchedulingPlans] ([DecidedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingPlans_SchoolId_AcademicYearId_Kind_CreatedAt] ON [dbo].[SchedulingPlans] ([SchoolId], [AcademicYearId], [Kind], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingRequirements_SchoolId_GradeId] ON [dbo].[SchedulingRequirements] ([SchoolId], [GradeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingRequirements_SchoolId_ResourceId] ON [dbo].[SchedulingRequirements] ([SchoolId], [ResourceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingRequirements_SchoolId_SubjectId] ON [dbo].[SchedulingRequirements] ([SchoolId], [SubjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_SchedulingRequirements_Grade] ON [dbo].[SchedulingRequirements] ([SchoolId], [AcademicYearId], [GradeId], [SubjectId]) WHERE [SectionId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_SchedulingRequirements_Section] ON [dbo].[SchedulingRequirements] ([SchoolId], [AcademicYearId], [SectionId], [SubjectId]) WHERE [SectionId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SchedulingResources_SchoolId_Name] ON [dbo].[SchedulingResources] ([SchoolId], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingRules_CreatedById] ON [dbo].[SchedulingRules] ([CreatedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingRules_SchoolId_AcademicYearId] ON [dbo].[SchedulingRules] ([SchoolId], [AcademicYearId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingTeachers_SchoolId_SchoolTeacherId] ON [dbo].[SchedulingTeachers] ([SchoolId], [SchoolTeacherId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_SchedulingTeacherSubjects_SchoolId_SubjectId] ON [dbo].[SchedulingTeacherSubjects] ([SchoolId], [SubjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    CREATE INDEX [IX_TimetableCellResources_SchoolId_ResourceId] ON [dbo].[TimetableCellResources] ([SchoolId], [ResourceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229183018_SmartAcademicScheduling'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261229183018_SmartAcademicScheduling', N'10.0.16');
END;

COMMIT;
GO

