using System.Security.Claims;
using System.Text.Json;
using LastClue.Application.Admin;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Progress;
using LastClue.Web.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LastClue.Web.Controllers;

/// <summary>
/// Administration API. Every action is admin-only, every change is audited, and nothing is ever
/// deleted: users are blocked, case versions are retired and settings get a new version.
/// </summary>
[Authorize(Policy = "AdminOnly")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AdminErrorDetails]
public sealed class AdminController(
    ICaseLibraryService cases,
    IAuditService audit,
    IAdminUserService users,
    IAdminGameMonitor games,
    IAdminSettingsService settings) : ApiControllerBase
{
    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>Creates the first five reviewed fallback families in one transaction.</summary>
    [HttpPost("cases/bootstrap")]
    public async Task<IActionResult> Bootstrap([FromBody] BootstrapRequest request, CancellationToken cancellationToken)
    {
        var result = await cases.BootstrapAsync(request, ActorId, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpGet("audit")]
    public async Task<IActionResult> Audit(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return Ok(await audit.GetAsync(p, size, cancellationToken));
    }

    [HttpGet("users")]
    public async Task<IActionResult> Users(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return Ok(await users.ListAsync(p, size, cancellationToken));
    }

    /// <summary>Blocks (or unblocks) future sign-in and room entry. History is kept.</summary>
    [HttpPut("users/{userId}/block")]
    public async Task<IActionResult> Block(string userId, [FromBody] BlockRequest request, CancellationToken cancellationToken) =>
        Ok(await users.SetBlockedAsync(ActorId, userId, request?.Blocked ?? true, cancellationToken));

    /// <summary>Public game status only: never scripts, roles, criminal identity or clues.</summary>
    [HttpGet("games")]
    public async Task<IActionResult> Games(string? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return Ok(await games.ListAsync(status, p, size, cancellationToken));
    }

    [HttpGet("cases")]
    public async Task<IActionResult> Cases(CancellationToken cancellationToken) =>
        Ok(await cases.GetLibraryAsync(cancellationToken));

    [HttpPost("cases")]
    public async Task<IActionResult> CreateFamily([FromBody] CreateCaseFamilyRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await cases.CreateFamilyAsync(ActorId, request, cancellationToken));

    [HttpPost("cases/{templateId:guid}/versions")]
    public async Task<IActionResult> CreateVersion(
        Guid templateId, [FromBody] CreateCaseVersionRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created,
            await cases.CreateVersionAsync(ActorId, templateId, request, cancellationToken));

    [HttpPost("case-versions/{versionId:guid}/validate")]
    public async Task<IActionResult> Validate(Guid versionId, CancellationToken cancellationToken) =>
        Ok(await cases.ValidateAsync(ActorId, versionId, cancellationToken));

    [HttpPost("case-versions/{versionId:guid}/review")]
    public async Task<IActionResult> Review(
        Guid versionId, [FromBody] CaseReviewRequest request, CancellationToken cancellationToken) =>
        Ok(await cases.ReviewAsync(ActorId, versionId, request, cancellationToken));

    [HttpPost("case-versions/{versionId:guid}/publish")]
    public async Task<IActionResult> Publish(Guid versionId, CancellationToken cancellationToken) =>
        Ok(await cases.PublishAsync(ActorId, versionId, cancellationToken));

    [HttpPost("case-versions/{versionId:guid}/retire")]
    public async Task<IActionResult> Retire(Guid versionId, CancellationToken cancellationToken) =>
        Ok(await cases.RetireAsync(ActorId, versionId, cancellationToken));

    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken cancellationToken) =>
        Ok(await settings.GetCurrentAsync(cancellationToken));

    /// <summary>Publishes a new settings version for future games. Running games keep theirs.</summary>
    [HttpPut("settings")]
    public async Task<IActionResult> PublishSettings([FromBody] JsonElement values, CancellationToken cancellationToken)
    {
        if (values.ValueKind != JsonValueKind.Object)
            throw new ValidationException("Settings must be a JSON object.");
        return Ok(await settings.PublishAsync(ActorId, values.GetRawText(), cancellationToken));
    }

    public sealed record BlockRequest(bool Blocked);
}

/// <summary>
/// Admins need to know why a change was refused (which validation rule, which publish rule).
/// Domain messages are written for that and carry no secrets, so admin routes return them
/// instead of the generic text players see.
/// </summary>
internal sealed class AdminErrorDetailsAttribute : Attribute, IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var exception = context.Exception;
        // An exception built without a detail falls back to .NET's "Exception of type ..." text.
        var hasDetail = !exception.Message.StartsWith("Exception of type", StringComparison.Ordinal);
        context.Result = exception switch
        {
            DuplicateException => Result(context, 409, "DUPLICATE", "That item already exists."),
            ValidationException invalid when hasDetail => Result(context, 400, "INVALID_INPUT", exception.Message, invalid.Fields),
            ConflictException when hasDetail => Result(context, 409, "CONFLICT", exception.Message),
            _ => null
        };
        context.ExceptionHandled = context.Result is not null;
    }

    private static ObjectResult Result(
        ExceptionContext context, int status, string code, string message,
        IReadOnlyDictionary<string, string>? fields = null) =>
        new(new ApiError(code, message, ApiRequest.CorrelationId(context.HttpContext), Fields: fields)) { StatusCode = status };
}
