using LastClue.Application.GameState;
using LastClue.Application.Progress;

namespace LastClue.Application.Admin;

/// <summary>
/// Writes admin audit rows. The caller saves them in the same transaction as the change it
/// records, so an audit row exists exactly when the change does.
/// </summary>
public interface IAuditService
{
    void Write(string actorId, string action, string entityType, string entityId, AuditDetails details);

    Task<PagedResult<AdminAuditDto>> GetAsync(int page, int pageSize, CancellationToken cancellationToken = default);
}

public sealed record AdminAuditDto(
    Guid Id,
    string ActorId,
    string Action,
    string EntityType,
    string EntityId,
    DateTime OccurredAt,
    string SafeDetailsJson,
    string? ActorName = null,
    string? EntityName = null);

/// <summary>Lists accounts for the admin pages and blocks or unblocks them.</summary>
public interface IAdminUserService
{
    Task<PagedResult<AdminUserDto>> ListAsync(int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>Blocks or unblocks an account. Nothing is deleted and the change is audited.</summary>
    Task<AdminUserDto> SetBlockedAsync(
        string actorId, string userId, bool blocked, CancellationToken cancellationToken = default);
}

public sealed record AdminUserDto(
    string Id,
    string Email,
    string DisplayName,
    string Role,
    bool IsBlocked,
    DateTime CreatedAt);

/// <summary>The public game monitor. It only ever returns <see cref="AdminGameStatusDto"/>.</summary>
public interface IAdminGameMonitor
{
    Task<PagedResult<AdminGameStatusDto>> ListAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken = default);
}

/// <summary>Reads the current game settings and publishes new versions.</summary>
public interface IAdminSettingsService
{
    Task<AdminSettingsDto> GetCurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes a new settings version for future games only. Running games keep the copy
    /// they started with.
    /// </summary>
    Task<AdminSettingsDto> PublishAsync(
        string actorId, string valuesJson, CancellationToken cancellationToken = default);
}

public sealed record AdminSettingsDto(
    int VersionNo,
    DateTime PublishedAt,
    string ChangedBy,
    string ValuesJson);
