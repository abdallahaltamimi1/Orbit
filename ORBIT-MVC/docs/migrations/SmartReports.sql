BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228172722_SmartReports'
)
BEGIN
    CREATE TABLE [ai].[SmartReports] (
        [Id] uniqueidentifier NOT NULL,
        [OwnerUserId] uniqueidentifier NOT NULL,
        [SchoolId] uniqueidentifier NOT NULL,
        [Title] nvarchar(400) NOT NULL,
        [RequestText] nvarchar(4000) NOT NULL,
        [Language] char(2) NOT NULL,
        [SpecificationJson] nvarchar(max) NOT NULL,
        [SnapshotJson] nvarchar(max) NOT NULL,
        [Fingerprint] char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [WrittenByAi] bit NOT NULL,
        [CreatedAt] datetimeoffset(3) NOT NULL,
        CONSTRAINT [PK_SmartReports] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_SmartReports_Json] CHECK (ISJSON([SpecificationJson]) = 1 AND ISJSON([SnapshotJson]) = 1),
        CONSTRAINT [CK_SmartReports_Language] CHECK ([Language] IN ('ar', 'en')),
        CONSTRAINT [CK_SmartReports_Size] CHECK (DATALENGTH([SnapshotJson]) <= 8388608),
        CONSTRAINT [FK_SmartReports_AspNetUsers_OwnerUserId] FOREIGN KEY ([OwnerUserId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
        CONSTRAINT [FK_SmartReports_Schools_SchoolId] FOREIGN KEY ([SchoolId]) REFERENCES [dbo].[Schools] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228172722_SmartReports'
)
BEGIN
    CREATE INDEX [IX_SmartReports_Created] ON [ai].[SmartReports] ([CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228172722_SmartReports'
)
BEGIN
    CREATE INDEX [IX_SmartReports_Owner_School_Created] ON [ai].[SmartReports] ([OwnerUserId], [SchoolId], [CreatedAt] DESC);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228172722_SmartReports'
)
BEGIN
    CREATE INDEX [IX_SmartReports_SchoolId] ON [ai].[SmartReports] ([SchoolId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228172722_SmartReports'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228172722_SmartReports', N'10.0.16');
END;

COMMIT;
GO

