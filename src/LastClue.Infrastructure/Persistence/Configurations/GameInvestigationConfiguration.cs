using LastClue.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LastClue.Infrastructure.Persistence.Configurations;

internal sealed class GameInvestigationConfiguration : IEntityTypeConfiguration<GameInvestigation>
{
    public void Configure(EntityTypeBuilder<GameInvestigation> builder)
    {
        builder.ToTable("GameInvestigations", table =>
            table.HasCheckConstraint("CK_GameInvestigations_Round", "[Round] BETWEEN 1 AND 3"));
        builder.HasKey(x => x.Id).IsClustered(false);
        builder.Property(x => x.ActorId).HasMaxLength(450);
        builder.Property(x => x.Kind).HasMaxLength(24).IsUnicode(false);
        builder.Property(x => x.Subject).HasMaxLength(100);
        builder.Property(x => x.TargetId).HasMaxLength(450);
        builder.Property(x => x.Text).HasMaxLength(500);
        builder.Property(x => x.At).HasPrecision(3);
        builder.HasIndex(x => new { x.GameId, x.Round });
        builder.HasOne<Game>().WithMany(x => x.Investigations).HasForeignKey(x => x.GameId);
        builder.HasOne<GamePlayer>().WithMany().HasForeignKey(x => new { x.GameId, x.ActorId })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
