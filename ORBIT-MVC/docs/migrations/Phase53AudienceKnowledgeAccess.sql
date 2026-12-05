BEGIN TRANSACTION;
ALTER TABLE [ai].[KnowledgeSources] ADD [Audience] int NOT NULL DEFAULT 0;

EXEC(N'UPDATE [ai].[KnowledgeSources] SET [Audience] = CASE WHEN [SchoolKind] IN (''CurriculumResource'', ''EducationalMaterial'') THEN 7 ELSE 3 END WHERE [Scope] = ''School''')

EXEC(N'ALTER TABLE [ai].[KnowledgeSources] ADD CONSTRAINT [CK_KnowledgeSources_Audience_Scope] CHECK (([Scope] = ''School'' AND [Audience] BETWEEN 1 AND 7) OR ([Scope] <> ''School'' AND [Audience] = 0))')

EXEC(N'ALTER TABLE [ai].[KnowledgeSources] ADD CONSTRAINT [CK_KnowledgeSources_Audience_Values] CHECK ([Audience] BETWEEN 0 AND 7)')

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261205124506_Phase53AudienceKnowledgeAccess', N'10.0.14');

COMMIT;
GO

