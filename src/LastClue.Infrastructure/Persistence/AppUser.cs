using Microsoft.AspNetCore.Identity;

namespace LastClue.Infrastructure.Persistence;

public sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;
    public string AvatarSeed { get; set; } = string.Empty;
    /// <summary>The unlocked title the player shows under their name, if they picked one.</summary>
    public string? TitleCode { get; set; }
    public bool IsBlocked { get; set; }
    public DateTime CreatedAt { get; set; }
}
