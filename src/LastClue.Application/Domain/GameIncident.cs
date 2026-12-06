namespace LastClue.Application.Domain;

/// <summary>
/// A random event that has fired in a game: a blackout, a new witness, an anonymous message or a
/// surprise clue. Its text is read from the case on view; only the message has a recipient.
/// </summary>
public sealed class GameIncident
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public byte Round { get; set; }

    /// <summary>The case event's key.</summary>
    public string EventKey { get; set; } = string.Empty;

    /// <summary>One of <see cref="Cases.CaseEventKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The player an anonymous message reached.</summary>
    public string? RecipientId { get; set; }

    public DateTime At { get; set; }
}
