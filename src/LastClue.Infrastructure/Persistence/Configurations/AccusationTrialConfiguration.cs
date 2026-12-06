using LastClue.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LastClue.Infrastructure.Persistence.Configurations;

internal sealed class AccusationTrialConfiguration : IEntityTypeConfiguration<AccusationTrial>
{
    public void Configure(EntityTypeBuilder<AccusationTrial> builder)
    {
        builder.ToTable("AccusationTrials", table =>
            table.HasCheckConstraint("CK_AccusationTrials_Round", "[Round] BETWEEN 1 AND 3"));
        builder.HasKey(x => new { x.GameId, x.Round }).IsClustered(false);
        builder.Property(x => x.TargetId).HasMaxLength(450);
        builder.Property(x => x.EvidenceJson).HasMaxLength(1000);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.Stage).HasConversion<byte>();
        builder.HasOne<Game>().WithMany(x => x.Trials).HasForeignKey(x => x.GameId);
        builder.HasOne<GamePlayer>().WithMany().HasForeignKey(x => new { x.GameId, x.TargetId })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
