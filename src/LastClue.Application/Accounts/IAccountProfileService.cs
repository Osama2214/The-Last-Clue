namespace LastClue.Application.Accounts;

/// <summary>Lets players change how they appear to others: their display name and avatar.</summary>
public interface IAccountProfileService
{
    /// <summary>
    /// Saves the name and avatar, and the title when one is given (an empty title clears it).
    /// Returns false when the user does not exist.
    /// </summary>
    Task<bool> UpdateAsync(string userId, string displayName, string avatar, string? title = null, CancellationToken cancellationToken = default);
}
