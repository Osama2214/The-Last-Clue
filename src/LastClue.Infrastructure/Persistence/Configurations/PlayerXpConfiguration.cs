using LastClue.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LastClue.Infrastructure.Persistence.Configurations;

internal sealed class PlayerXpConfiguration : IEntityTypeConfiguration<PlayerXp>
{
    public void Configure(EntityTypeBuilder<PlayerXp> builder)
    {
        builder.ToTable("PlayerXp", table => table.HasCheckConstraint("CK_PlayerXp_Amount", "[Amount] >= 0"));
        builder.HasKey(x => x.Id).IsClustered(false);
        builder.Property(x => x.UserId).HasMaxLength(450);
        builder.Property(x => x.BreakdownJson).HasMaxLength(1000);
        builder.Property(x => x.AwardedAt).HasPrecision(3);
        // One award per player per game, even if finalization is retried.
        builder.HasIndex(x => new { x.GameId, x.UserId }).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.AwardedAt });
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId);
    }
}
