BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202001941_AddQuickReconnect'
)
BEGIN
    ALTER TABLE [GamePlayers] ADD [GraceFromRecovery] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202001941_AddQuickReconnect'
)
BEGIN
    ALTER TABLE [GamePlayers] ADD [QuickReconnects] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202001941_AddQuickReconnect'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261202001941_AddQuickReconnect', N'10.0.12');
END;

COMMIT;
GO

