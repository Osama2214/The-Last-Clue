using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using LastClue.Application.Accounts;
using LastClue.Application.Progress;
using LastClue.Application.Security;
using LastClue.Web.Api;
using LastClue.Web.Avatars;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>The caller's own progress. There is no route that reads another user's profile.</summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfilesController(IProfileService profiles, IAccountProfileService accounts, IAvatarService avatars) : ApiControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken cancellationToken) =>
        Ok(await profiles.GetMeAsync(UserId, cancellationToken));

    [HttpGet("me/history")]
    public async Task<IActionResult> History(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return Ok(await profiles.GetHistoryAsync(UserId, p, size, cancellationToken));
    }

    /// <summary>Changes the caller's display name and chosen avatar.</summary>
    [HttpPut("me")]
    public async Task<IActionResult> Update(ProfileUpdateRequest request, CancellationToken cancellationToken)
    {
        var name = request.DisplayName.Trim();
        if (name.Length == 0)
            return Invalid("displayName", "Enter a display name.");
        if (!avatars.IsKey(request.Avatar))
            return Invalid("avatar", "Choose one of the pictures.");

        // Locked pictures and titles open with levels and achievements. A picture the player
        // already wears stays theirs.
        var me = await profiles.GetMeAsync(UserId, cancellationToken);
        var level = me.Progression?.Level ?? 1;
        if (AvatarUnlocks.LevelOf(request.Avatar) > level && request.Avatar != me.AvatarSeed)
            return Invalid("avatar", "This picture is still locked.");
        var title = request.Title?.Trim();
        if (!string.IsNullOrEmpty(title)
            && me.Progression?.Titles.Any(candidate => candidate.Code == title && candidate.Unlocked) != true)
            return Invalid("title", "This title is still locked.");

        return await accounts.UpdateAsync(UserId, name, request.Avatar, title, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    private ObjectResult Invalid(string field, string message) =>
        BadRequest(new ApiError("INVALID_INPUT", message, ApiRequest.CorrelationId(HttpContext),
            Fields: new Dictionary<string, string> { [field] = message }));
}

public sealed record ProfileUpdateRequest(
    [Required, StringLength(InputRules.DisplayNameMaxLength)] string DisplayName,
    [Required, StringLength(80)] string Avatar,
    [StringLength(40)] string? Title = null);
