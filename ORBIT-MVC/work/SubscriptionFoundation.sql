BEGIN TRANSACTION;
CREATE TABLE [dbo].[SchoolTeacherSubscriptionPermissions] (
    [SchoolTeacherId] uniqueidentifier NOT NULL,
    [Publishing] bit NOT NULL,
    [Assignments] bit NOT NULL,
    [LessonPublishing] bit NOT NULL,
    [Planning] bit NOT NULL,
    [Labs] bit NOT NULL,
    [Classes] bit NOT NULL,
    [BasicReports] bit NOT NULL,
    [AdvancedReports] bit NOT NULL,
    [Productivity] bit NOT NULL,
    [UpdatedByUserId] uniqueidentifier NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_SchoolTeacherSubscriptionPermissions] PRIMARY KEY ([SchoolTeacherId]),
    CONSTRAINT [FK_SchoolTeacherSubscriptionPermissions_AspNetUsers_UpdatedByUserId] FOREIGN KEY ([UpdatedByUserId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
    CONSTRAINT [FK_SchoolTeacherSubscriptionPermissions_SchoolTeachers_SchoolTeacherId] FOREIGN KEY ([SchoolTeacherId]) REFERENCES [dbo].[SchoolTeachers] ([Id])
);

CREATE TABLE [dbo].[Subscriptions] (
    [Id] uniqueidentifier NOT NULL,
    [OwnerKind] varchar(7) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [TeacherUserId] uniqueidentifier NULL,
    [SchoolId] uniqueidentifier NULL,
    [PlanId] varchar(20) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [ProActivatedAt] datetimeoffset NULL,
    [ProExpiresAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_Subscriptions] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Subscriptions_Owner] CHECK (([OwnerKind]='Teacher' AND [TeacherUserId] IS NOT NULL AND [SchoolId] IS NULL AND [PlanId] IN ('teacher-free','teacher-pro')) OR ([OwnerKind]='School' AND [TeacherUserId] IS NULL AND [SchoolId] IS NOT NULL AND [PlanId] IN ('school-starter','school-pro'))),
    CONSTRAINT [CK_Subscriptions_ProDates] CHECK (([PlanId] IN ('teacher-free','school-starter') AND [ProActivatedAt] IS NULL AND [ProExpiresAt] IS NULL) OR ([PlanId] IN ('teacher-pro','school-pro') AND [ProActivatedAt] IS NOT NULL AND ([ProExpiresAt] IS NULL OR [ProExpiresAt] > [ProActivatedAt]))),
    CONSTRAINT [FK_Subscriptions_AspNetUsers_TeacherUserId] FOREIGN KEY ([TeacherUserId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
    CONSTRAINT [FK_Subscriptions_Schools_SchoolId] FOREIGN KEY ([SchoolId]) REFERENCES [dbo].[Schools] ([Id])
);

CREATE TABLE [dbo].[SubscriptionAdminAudits] (
    [Id] uniqueidentifier NOT NULL,
    [SubscriptionId] uniqueidentifier NOT NULL,
    [AdminId] uniqueidentifier NOT NULL,
    [Action] varchar(12) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [Reason] nvarchar(500) NOT NULL,
    [PreviousPlanId] varchar(20) NOT NULL,
    [NewPlanId] varchar(20) NOT NULL,
    [PreviousProExpiresAt] datetimeoffset NULL,
    [NewProExpiresAt] datetimeoffset NULL,
    [OccurredAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SubscriptionAdminAudits] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_SubscriptionAdminAudits_Action] CHECK ([Action] IN ('Activate','Extend','Reactivate','Downgrade')),
    CONSTRAINT [CK_SubscriptionAdminAudits_Reason] CHECK (LEN(LTRIM(RTRIM([Reason]))) > 0),
    CONSTRAINT [FK_SubscriptionAdminAudits_AspNetUsers_AdminId] FOREIGN KEY ([AdminId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
    CONSTRAINT [FK_SubscriptionAdminAudits_Subscriptions_SubscriptionId] FOREIGN KEY ([SubscriptionId]) REFERENCES [dbo].[Subscriptions] ([Id])
);

CREATE TABLE [dbo].[SubscriptionLabSessions] (
    [Id] uniqueidentifier NOT NULL,
    [SubscriptionId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [TokenHash] binary(32) NOT NULL,
    [StartedAt] datetimeoffset NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SubscriptionLabSessions] PRIMARY KEY ([Id]),
    CONSTRAINT [AK_SubscriptionLabSessions_Id_SubscriptionId_ActorUserId] UNIQUE ([Id], [SubscriptionId], [ActorUserId]),
    CONSTRAINT [CK_SubscriptionLabSessions_Duration] CHECK ([ExpiresAt] = DATEADD(minute, 30, [StartedAt])),
    CONSTRAINT [FK_SubscriptionLabSessions_AspNetUsers_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
    CONSTRAINT [FK_SubscriptionLabSessions_Subscriptions_SubscriptionId] FOREIGN KEY ([SubscriptionId]) REFERENCES [dbo].[Subscriptions] ([Id])
);

CREATE TABLE [dbo].[SubscriptionUsageEvents] (
    [Id] uniqueidentifier NOT NULL,
    [SubscriptionId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [ResourceKind] varchar(12) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [ResourceId] uniqueidentifier NULL,
    [LabSessionId] uniqueidentifier NULL,
    [PeriodStart] date NOT NULL,
    [CountedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SubscriptionUsageEvents] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_SubscriptionUsageEvents_Period] CHECK ([PeriodStart] = DATEFROMPARTS(YEAR(SWITCHOFFSET([CountedAt], '+00:00')), MONTH(SWITCHOFFSET([CountedAt], '+00:00')), 1)),
    CONSTRAINT [CK_SubscriptionUsageEvents_Resource] CHECK (([ResourceKind]='Lab' AND [ResourceId] IS NULL AND [LabSessionId] IS NOT NULL) OR ([ResourceKind] IN ('Lesson','Assignment','Job') AND [ResourceId] IS NOT NULL AND [LabSessionId] IS NULL)),
    CONSTRAINT [FK_SubscriptionUsageEvents_AspNetUsers_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[AspNetUsers] ([Id]),
    CONSTRAINT [FK_SubscriptionUsageEvents_SubscriptionLabSessions_LabSessionId_SubscriptionId_ActorUserId] FOREIGN KEY ([LabSessionId], [SubscriptionId], [ActorUserId]) REFERENCES [dbo].[SubscriptionLabSessions] ([Id], [SubscriptionId], [ActorUserId]),
    CONSTRAINT [FK_SubscriptionUsageEvents_Subscriptions_SubscriptionId] FOREIGN KEY ([SubscriptionId]) REFERENCES [dbo].[Subscriptions] ([Id])
);

CREATE INDEX [IX_SchoolTeacherSubscriptionPermissions_UpdatedByUserId] ON [dbo].[SchoolTeacherSubscriptionPermissions] ([UpdatedByUserId]);

CREATE INDEX [IX_SubscriptionAdminAudits_AdminId] ON [dbo].[SubscriptionAdminAudits] ([AdminId]);

CREATE INDEX [IX_SubscriptionAdminAudits_SubscriptionId_OccurredAt_Id] ON [dbo].[SubscriptionAdminAudits] ([SubscriptionId], [OccurredAt], [Id]);

CREATE INDEX [IX_SubscriptionLabSessions_ActorUserId] ON [dbo].[SubscriptionLabSessions] ([ActorUserId]);

CREATE INDEX [IX_SubscriptionLabSessions_SubscriptionId_ActorUserId_ExpiresAt] ON [dbo].[SubscriptionLabSessions] ([SubscriptionId], [ActorUserId], [ExpiresAt]);

CREATE UNIQUE INDEX [IX_SubscriptionLabSessions_TokenHash] ON [dbo].[SubscriptionLabSessions] ([TokenHash]);

CREATE UNIQUE INDEX [IX_Subscriptions_SchoolId] ON [dbo].[Subscriptions] ([SchoolId]) WHERE [SchoolId] IS NOT NULL;

CREATE UNIQUE INDEX [IX_Subscriptions_TeacherUserId] ON [dbo].[Subscriptions] ([TeacherUserId]) WHERE [TeacherUserId] IS NOT NULL;

CREATE INDEX [IX_SubscriptionUsageEvents_ActorUserId] ON [dbo].[SubscriptionUsageEvents] ([ActorUserId]);

CREATE UNIQUE INDEX [IX_SubscriptionUsageEvents_LabSessionId] ON [dbo].[SubscriptionUsageEvents] ([LabSessionId]) WHERE [LabSessionId] IS NOT NULL;

CREATE INDEX [IX_SubscriptionUsageEvents_LabSessionId_SubscriptionId_ActorUserId] ON [dbo].[SubscriptionUsageEvents] ([LabSessionId], [SubscriptionId], [ActorUserId]);

CREATE UNIQUE INDEX [IX_SubscriptionUsageEvents_ResourceKind_ResourceId] ON [dbo].[SubscriptionUsageEvents] ([ResourceKind], [ResourceId]) WHERE [ResourceId] IS NOT NULL;

CREATE INDEX [IX_SubscriptionUsageEvents_SubscriptionId_ResourceKind_PeriodStart] ON [dbo].[SubscriptionUsageEvents] ([SubscriptionId], [ResourceKind], [PeriodStart]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261125065402_SubscriptionFoundation', N'10.0.14');

COMMIT;
GO

