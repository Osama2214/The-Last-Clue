BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206103646_AddAccusationTrials'
)
BEGIN
    ALTER TABLE [AccusationVotes] ADD [EvidenceJson] nvarchar(1000) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206103646_AddAccusationTrials'
)
BEGIN
    ALTER TABLE [AccusationVotes] ADD [Reason] nvarchar(250) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206103646_AddAccusationTrials'
)
BEGIN
    CREATE TABLE [AccusationTrials] (
        [GameId] uniqueidentifier NOT NULL,
        [Round] tinyint NOT NULL,
        [TargetId] nvarchar(450) NOT NULL,
        [EvidenceJson] nvarchar(1000) NOT NULL,
        [Reason] nvarchar(500) NULL,
        [Stage] tinyint NOT NULL,
        [FiledAt] datetime2(3) NOT NULL,
        [NotesJson] nvarchar(max) NOT NULL,
        [BallotsJson] nvarchar(max) NOT NULL,
        [Guilty] bit NULL,
        [GuiltyVotes] tinyint NOT NULL,
        [InnocentVotes] tinyint NOT NULL,
        [ResolvedAt] datetime2(3) NULL,
        CONSTRAINT [PK_AccusationTrials] PRIMARY KEY NONCLUSTERED ([GameId], [Round]),
        CONSTRAINT [CK_AccusationTrials_Round] CHECK ([Round] BETWEEN 1 AND 3),
        CONSTRAINT [FK_AccusationTrials_GamePlayers_GameId_TargetId] FOREIGN KEY ([GameId], [TargetId]) REFERENCES [GamePlayers] ([GameId], [UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AccusationTrials_Games_GameId] FOREIGN KEY ([GameId]) REFERENCES [Games] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206103646_AddAccusationTrials'
)
BEGIN
    CREATE INDEX [IX_AccusationTrials_GameId_TargetId] ON [AccusationTrials] ([GameId], [TargetId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206103646_AddAccusationTrials'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206103646_AddAccusationTrials', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206105036_AddGameInvestigations'
)
BEGIN
    CREATE TABLE [GameInvestigations] (
        [Id] uniqueidentifier NOT NULL,
        [GameId] uniqueidentifier NOT NULL,
        [Round] tinyint NOT NULL,
        [ActorId] nvarchar(450) NOT NULL,
        [Kind] varchar(24) NOT NULL,
        [Subject] nvarchar(100) NOT NULL,
        [TargetId] nvarchar(450) NULL,
        [Text] nvarchar(500) NULL,
        [Found] bit NOT NULL,
        [At] datetime2(3) NOT NULL,
        CONSTRAINT [PK_GameInvestigations] PRIMARY KEY NONCLUSTERED ([Id]),
        CONSTRAINT [CK_GameInvestigations_Round] CHECK ([Round] BETWEEN 1 AND 3),
        CONSTRAINT [FK_GameInvestigations_GamePlayers_GameId_ActorId] FOREIGN KEY ([GameId], [ActorId]) REFERENCES [GamePlayers] ([GameId], [UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_GameInvestigations_Games_GameId] FOREIGN KEY ([GameId]) REFERENCES [Games] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206105036_AddGameInvestigations'
)
BEGIN
    CREATE INDEX [IX_GameInvestigations_GameId_ActorId] ON [GameInvestigations] ([GameId], [ActorId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206105036_AddGameInvestigations'
)
BEGIN
    CREATE INDEX [IX_GameInvestigations_GameId_Round] ON [GameInvestigations] ([GameId], [Round]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206105036_AddGameInvestigations'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206105036_AddGameInvestigations', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206151846_AddGameIncidents'
)
BEGIN
    CREATE TABLE [GameIncidents] (
        [Id] uniqueidentifier NOT NULL,
        [GameId] uniqueidentifier NOT NULL,
        [Round] tinyint NOT NULL,
        [EventKey] varchar(40) NOT NULL,
        [Kind] varchar(16) NOT NULL,
        [RecipientId] nvarchar(450) NULL,
        [At] datetime2(3) NOT NULL,
        CONSTRAINT [PK_GameIncidents] PRIMARY KEY NONCLUSTERED ([Id]),
        CONSTRAINT [CK_GameIncidents_Round] CHECK ([Round] BETWEEN 1 AND 3),
        CONSTRAINT [FK_GameIncidents_Games_GameId] FOREIGN KEY ([GameId]) REFERENCES [Games] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206151846_AddGameIncidents'
)
BEGIN
    CREATE UNIQUE INDEX [IX_GameIncidents_GameId_EventKey] ON [GameIncidents] ([GameId], [EventKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206151846_AddGameIncidents'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206151846_AddGameIncidents', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [TitleCode] varchar(40) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    CREATE TABLE [PlayerXp] (
        [Id] uniqueidentifier NOT NULL,
        [GameId] uniqueidentifier NOT NULL,
        [UserId] nvarchar(450) NOT NULL,
        [Amount] int NOT NULL,
        [BreakdownJson] nvarchar(1000) NOT NULL,
        [AwardedAt] datetime2(3) NOT NULL,
        CONSTRAINT [PK_PlayerXp] PRIMARY KEY NONCLUSTERED ([Id]),
        CONSTRAINT [CK_PlayerXp_Amount] CHECK ([Amount] >= 0),
        CONSTRAINT [FK_PlayerXp_Games_GameId] FOREIGN KEY ([GameId]) REFERENCES [Games] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PlayerXp_GameId_UserId] ON [PlayerXp] ([GameId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    CREATE INDEX [IX_PlayerXp_UserId_AwardedAt] ON [PlayerXp] ([UserId], [AwardedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    DECLARE @latest uniqueidentifier = (SELECT TOP 1 Id FROM SettingsVersions ORDER BY VersionNo DESC);
    IF @latest IS NOT NULL
    BEGIN
        DECLARE @secrets TABLE (Code varchar(40), Name nvarchar(80), Metric varchar(40), Minimum int);
        INSERT INTO @secrets VALUES
            ('in-the-dark', N'In the Dark', 'blackoutWins', 1),
            ('whisper-campaign', N'Whisper Campaign', 'tipWins', 1),
            ('lie-detector', N'Lie Detector', 'contradictionsFound', 3),
            ('hidden-talent', N'Hidden Talent', 'abilityWins', 1);

        DECLARE @code varchar(40), @name nvarchar(80), @metric varchar(40), @minimum int;
        DECLARE secret_cursor CURSOR LOCAL FAST_FORWARD FOR SELECT Code, Name, Metric, Minimum FROM @secrets;
        OPEN secret_cursor;
        FETCH NEXT FROM secret_cursor INTO @code, @name, @metric, @minimum;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM AchievementDefinitions WHERE SettingsVersionId = @latest AND Code = @code)
            BEGIN
                INSERT INTO AchievementDefinitions (Id, SettingsVersionId, Code, Name, CriteriaJson)
                VALUES (NEWID(), @latest, @code, @name,
                    CONCAT('{"metric":"', @metric, '","minimum":', @minimum, '}'));
                UPDATE SettingsVersions
                SET ValuesJson = JSON_MODIFY(ValuesJson, 'append $.achievements', JSON_QUERY(
                    CONCAT('{"code":"', @code, '","name":"', @name, '","criteria":{"metric":"', @metric, '","minimum":', @minimum, '}}')))
                WHERE Id = @latest;
            END
            FETCH NEXT FROM secret_cursor INTO @code, @name, @metric, @minimum;
        END
        CLOSE secret_cursor;
        DEALLOCATE secret_cursor;
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    INSERT INTO PlayerXp (Id, GameId, UserId, Amount, BreakdownJson, AwardedAt)
    SELECT NEWID(), g.Id, p.UserId,
        CASE WHEN w.Won = 1 THEN 90 ELSE 50 END,
        CASE WHEN w.Won = 1 THEN '[{"code":"finished","amount":50},{"code":"won","amount":40}]'
             ELSE '[{"code":"finished","amount":50}]' END,
        COALESCE(g.CompletedAt, g.CreatedAt)
    FROM Games g
    JOIN GamePlayers p ON p.GameId = g.Id
    CROSS APPLY (SELECT CASE
        WHEN p.Role = 'Criminal' AND g.Outcome = 'CriminalWin' THEN 1
        WHEN p.Role <> 'Criminal' AND g.Outcome = 'DetectivesWin' THEN 1
        ELSE 0 END AS Won) w
    WHERE g.Status = 'Completed' AND g.Outcome IS NOT NULL AND p.DepartedAt IS NULL
      AND NOT EXISTS (SELECT 1 FROM PlayerXp x WHERE x.GameId = g.Id AND x.UserId = p.UserId);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261206153712_AddProgression'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261206153712_AddProgression', N'10.0.12');
END;

COMMIT;
GO

