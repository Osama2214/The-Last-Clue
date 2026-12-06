using LastClue.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LastClue.Infrastructure.Persistence.Configurations;

internal sealed class GameIncidentConfiguration : IEntityTypeConfiguration<GameIncident>
{
    public void Configure(EntityTypeBuilder<GameIncident> builder)
    {
        builder.ToTable("GameIncidents", table =>
            table.HasCheckConstraint("CK_GameIncidents_Round", "[Round] BETWEEN 1 AND 3"));
        builder.HasKey(x => x.Id).IsClustered(false);
        builder.Property(x => x.EventKey).HasColumnType("varchar(40)");
        builder.Property(x => x.Kind).HasColumnType("varchar(16)");
        builder.Property(x => x.RecipientId).HasMaxLength(450);
        builder.Property(x => x.At).HasPrecision(3);
        // One firing per event per game, even if two timers race.
        builder.HasIndex(x => new { x.GameId, x.EventKey }).IsUnique();
        builder.HasOne<Game>().WithMany(x => x.Incidents).HasForeignKey(x => x.GameId);
    }
}
