namespace LastClue.Application.Domain;

/// <summary>
/// The audience values stored in OutboxMessages.Audience. The dispatcher branches
/// on these values, so keep them centralized next to the entity.
/// </summary>
public static class OutboxAudience
{
    public const string Public = "Public";
    public const string Private = "Private";
}
