using LastClue.Application.Admin;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Progress;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Admin;

internal sealed class AuditService(AppDbContext database, IClock clock) : IAuditService
{
    public void Write(string actorId, string action, string entityType, string entityId, AuditDetails details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentNullException.ThrowIfNull(details);

        database.AdminAudit.Add(new AdminAudit
        {
            Id = Guid.NewGuid(),
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAt = clock.UtcNow,
            SafeDetailsJson = details.ToJson()
        });
    }

    public async Task<PagedResult<AdminAuditDto>> GetAsync(
        int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = database.AdminAudit.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(entry => new AdminAuditDto(
                entry.Id, entry.ActorId, entry.Action, entry.EntityType, entry.EntityId,
                entry.OccurredAt, entry.SafeDetailsJson))
            .ToListAsync(cancellationToken);
        return new PagedResult<AdminAuditDto>(items, page, pageSize, total);
    }
}

internal sealed class AdminUserService(AppDbContext database, IAuditService audit) : IAdminUserService
{
    public async Task<PagedResult<AdminUserDto>> ListAsync(
        int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var total = await database.Users.CountAsync(cancellationToken);
        var users = await database.Users.AsNoTracking()
            .OrderByDescending(user => user.CreatedAt)
            .ThenBy(user => user.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var roles = await RolesAsync(users.Select(user => user.Id).ToArray(), cancellationToken);
        return new PagedResult<AdminUserDto>(
            users.Select(user => ToDto(user, roles)).ToArray(), page, pageSize, total);
    }

    public async Task<AdminUserDto> SetBlockedAsync(
        string actorId, string userId, bool blocked, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (string.Equals(actorId, userId, StringComparison.Ordinal))
            throw new ValidationException("You cannot block your own account.");

        var user = await database.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken)
            ?? throw new NotFoundException();

        if (user.IsBlocked != blocked)
        {
            user.IsBlocked = blocked;
            // A new stamp makes every open session fail its next cookie check.
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            audit.Write(actorId, blocked ? "user-block" : "user-unblock", "User", user.Id,
                AuditDetails.Empty.With("blocked", blocked));
            await database.SaveChangesAsync(cancellationToken);
        }

        var roles = await RolesAsync([user.Id], cancellationToken);
        return ToDto(user, roles);
    }

    private async Task<ILookup<string, string>> RolesAsync(string[] userIds, CancellationToken cancellationToken)
    {
        var rows = await (
            from userRole in database.UserRoles.AsNoTracking()
            join role in database.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userIds.Contains(userRole.UserId)
            select new { userRole.UserId, role.Name }
        ).ToListAsync(cancellationToken);
        return rows.ToLookup(row => row.UserId, row => row.Name ?? string.Empty);
    }

    private static AdminUserDto ToDto(AppUser user, ILookup<string, string> roles) => new(
        user.Id,
        user.Email ?? string.Empty,
        user.DisplayName,
        roles[user.Id].Contains(AccountIdentity.Admin) ? AccountIdentity.Admin : AccountIdentity.Player,
        user.IsBlocked,
        user.CreatedAt);
}

internal sealed class AdminGameMonitor(AppDbContext database, IClock clock) : IAdminGameMonitor
{
    public async Task<PagedResult<AdminGameStatusDto>> ListAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = database.Games.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<GameStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ValidationException("Unknown game status.");
            query = query.Where(game => game.Status == parsed);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(game => game.CreatedAt)
            .ThenBy(game => game.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(game => new
            {
                game.Id, game.RoomId, game.Status, game.Round, game.Phase, game.StateVersion,
                game.CreatedAt, game.CompletedAt, game.CancellationReason,
                PlayerCount = game.Players.Count(),
                DetectiveCount = game.Players.Count(player => player.Role == GameRole.Detective),
                Case = database.GameCases
                    .Where(gameCase => gameCase.GameId == game.Id)
                    .Select(gameCase => new { gameCase.Source, gameCase.CaseVariantId })
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        var now = clock.UtcNow;
        // Only public status fields are projected: no scripts, roles of individual players,
        // criminal identity, clue bodies or case payloads ever leave the database here.
        var items = rows.Select(row => new AdminGameStatusDto(
            row.Id,
            row.RoomId,
            row.Status.ToString(),
            row.Round,
            row.Phase.ToString(),
            row.StateVersion,
            now,
            row.CreatedAt,
            row.PlayerCount,
            row.DetectiveCount,
            row.Case?.Source.ToString(),
            row.Case?.CaseVariantId,
            row.Status is GameStatus.Starting or GameStatus.Active,
            row.CompletedAt,
            row.CancellationReason)).ToArray();

        return new PagedResult<AdminGameStatusDto>(items, page, pageSize, total);
    }
}

internal sealed class AdminSettingsService(
    AppDbContext database,
    IUnitOfWork unitOfWork,
    IAuditService audit,
    IClock clock) : IAdminSettingsService
{
    public async Task<AdminSettingsDto> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var current = await database.SettingsVersions.AsNoTracking()
            .OrderByDescending(version => version.VersionNo)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException();
        return ToDto(current);
    }

    public async Task<AdminSettingsDto> PublishAsync(
        string actorId, string valuesJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        var settings = SettingsValidator.Parse(valuesJson);

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the newest version so two publishes cannot both become version N + 1.
            var previous = await database.SettingsVersions
                .FromSql($"SELECT TOP (1) * FROM [SettingsVersions] WITH (UPDLOCK, HOLDLOCK) ORDER BY [VersionNo] DESC")
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            var versionNo = (previous?.VersionNo ?? 0) + 1;

            var version = new SettingsVersion
            {
                Id = Guid.NewGuid(),
                VersionNo = versionNo,
                ValuesJson = valuesJson,
                PublishedAt = clock.UtcNow,
                ChangedBy = actorId
            };
            database.SettingsVersions.Add(version);
            database.RankDefinitions.AddRange(settings.Ranks.Select(rank => new RankDefinition
            {
                SettingsVersionId = version.Id,
                Code = rank.Code,
                Name = rank.Name,
                MinPoints = rank.MinPoints
            }));
            database.AchievementDefinitions.AddRange(settings.Achievements.Select(achievement => new AchievementDefinition
            {
                SettingsVersionId = version.Id,
                Code = achievement.Code,
                Name = achievement.Name,
                CriteriaJson = SettingsValidator.SerializeCriteria(achievement.Criteria)
            }));

            var details = AuditDetails.Empty.With("settingsVersionNo", versionNo);
            if (previous is not null)
                details.With("previousVersionNo", previous.VersionNo);
            audit.Write(actorId, "settings-publish", "SettingsVersion", version.Id.ToString(), details);

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return ToDto(version);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static AdminSettingsDto ToDto(SettingsVersion version) =>
        new(version.VersionNo, version.PublishedAt, version.ChangedBy, version.ValuesJson);
}
