-- Required by SQL Server for filtered indexes.
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
GO

BEGIN TRANSACTION;

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'[dbo].[GenerationJobs]') AND [name] = N'AiWaitMs'
)
BEGIN
    ALTER TABLE [dbo].[GenerationJobs] ADD [AiWaitMs] int NOT NULL CONSTRAINT [DF_GenerationJobs_AiWaitMs] DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'[dbo].[GenerationJobs]') AND [name] = N'LeaseOwner'
)
BEGIN
    ALTER TABLE [dbo].[GenerationJobs] ADD [LeaseOwner] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'[dbo].[GenerationJobs]') AND [name] = N'LocalLoadMs'
)
BEGIN
    ALTER TABLE [dbo].[GenerationJobs] ADD [LocalLoadMs] int NOT NULL CONSTRAINT [DF_GenerationJobs_LocalLoadMs] DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT 1 FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127180748_AddGenerationJobTiming'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127180748_AddGenerationJobTiming', N'10.0.12');
END;

COMMIT;
GO
