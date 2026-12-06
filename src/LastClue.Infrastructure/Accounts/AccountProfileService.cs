using LastClue.Application.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Accounts;

internal sealed class AccountProfileService(AppDbContext database) : IAccountProfileService
{
    public async Task<bool> UpdateAsync(string userId, string displayName, string avatar, string? title = null, CancellationToken cancellationToken = default)
    {
        var user = await database.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        if (user is null) return false;

        user.DisplayName = displayName;
        user.AvatarSeed = avatar;
        if (title is not null)
            user.TitleCode = title.Length == 0 ? null : title;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }
}
