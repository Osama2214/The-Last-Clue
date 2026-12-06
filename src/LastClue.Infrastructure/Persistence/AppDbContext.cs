using LastClue.Application.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LastClue.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomMember> RoomMembers => Set<RoomMember>();
    public DbSet<Game> Games => Set<Game>();
    public DbSet<GamePlayer> GamePlayers => Set<GamePlayer>();
    public DbSet<SettingsVersion> SettingsVersions => Set<SettingsVersion>();
    public DbSet<PlayerConnection> PlayerConnections => Set<PlayerConnection>();
    public DbSet<CaseTemplate> CaseTemplates => Set<CaseTemplate>();
    public DbSet<CaseVersion> CaseVersions => Set<CaseVersion>();
    public DbSet<CaseVariant> CaseVariants => Set<CaseVariant>();
    public DbSet<GameCase> GameCases => Set<GameCase>();
    public DbSet<GameClue> GameClues => Set<GameClue>();
    public DbSet<ClueRecipient> ClueRecipients => Set<ClueRecipient>();
    public DbSet<GenerationJob> GenerationJobs => Set<GenerationJob>();
    public DbSet<Statement> Statements => Set<Statement>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<AccusationVote> AccusationVotes => Set<AccusationVote>();
    public DbSet<Arrest> Arrests => Set<Arrest>();
    public DbSet<AccusationTrial> AccusationTrials => Set<AccusationTrial>();
    public DbSet<GameInvestigation> GameInvestigations => Set<GameInvestigation>();
    public DbSet<GameIncident> GameIncidents => Set<GameIncident>();
    public DbSet<PendingScoreEvent> PendingScoreEvents => Set<PendingScoreEvent>();
    public DbSet<ScoreEntry> ScoreEntries => Set<ScoreEntry>();
    public DbSet<RankDefinition> RankDefinitions => Set<RankDefinition>();
    public DbSet<AchievementDefinition> AchievementDefinitions => Set<AchievementDefinition>();
    public DbSet<PlayerAchievement> PlayerAchievements => Set<PlayerAchievement>();
    public DbSet<PlayerXp> PlayerXp => Set<PlayerXp>();
    public DbSet<AdminAudit> AdminAudit => Set<AdminAudit>();
    public DbSet<ActionReceipt> ActionReceipts => Set<ActionReceipt>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        // Every time is stored in UTC; reading it back (nullable ones too) marks it as UTC, so it goes out with a "Z"
        // and a browser in another time zone does not take it for local time (the phase timer did).
        configurationBuilder.Properties<DateTime>().HavePrecision(3).HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<AppUser>(user =>
        {
            user.Property(x => x.DisplayName).HasMaxLength(80);
            user.Property(x => x.TitleCode).HasColumnType("varchar(40)");
            user.Property(x => x.AvatarSeed).HasMaxLength(80);
        });
        // Limit Identity provider and role keys so their composite indexes fit SQL Server.
        builder.Entity<IdentityRole>().Property(x => x.Id).HasMaxLength(128);
        builder.Entity<IdentityUserLogin<string>>(login =>
        {
            login.Property(x => x.LoginProvider).HasMaxLength(128);
            login.Property(x => x.ProviderKey).HasMaxLength(128);
        });
        builder.Entity<IdentityUserToken<string>>(token =>
        {
            token.Property(x => x.LoginProvider).HasMaxLength(128);
            token.Property(x => x.Name).HasMaxLength(128);
        });
        builder.Entity<IdentityUserRole<string>>().HasKey(x => new { x.UserId, x.RoleId }).IsClustered(false);
        builder.Entity<IdentityUserToken<string>>().HasKey(x => new { x.UserId, x.LoginProvider, x.Name }).IsClustered(false);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var foreignKey in builder.Model.GetEntityTypes().SelectMany(entity => entity.GetForeignKeys()))
        {
            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
