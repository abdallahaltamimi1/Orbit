BEGIN TRANSACTION;
ALTER TABLE [ai].[KnowledgeSources] DROP CONSTRAINT [CK_KnowledgeSources_Audience_Scope];

ALTER TABLE [ai].[KnowledgeSources] DROP CONSTRAINT [CK_KnowledgeSources_Audience_Values];

DECLARE @var nvarchar(max);
SELECT @var = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[ai].[KnowledgeSources]') AND [c].[name] = N'Audience');
IF @var IS NOT NULL EXEC(N'ALTER TABLE [ai].[KnowledgeSources] DROP CONSTRAINT ' + @var + ';');
ALTER TABLE [ai].[KnowledgeSources] DROP COLUMN [Audience];

DELETE FROM [__EFMigrationsHistory]
WHERE [MigrationId] = N'20261205124506_Phase53AudienceKnowledgeAccess';

COMMIT;
GO

