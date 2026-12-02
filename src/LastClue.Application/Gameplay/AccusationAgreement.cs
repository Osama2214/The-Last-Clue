using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Pure detective-agreement rule. One detective's vote is enough; two detectives must both vote
/// for the same target. Different or missing votes produce no arrest and consume no accusation.
/// </summary>
public static class AccusationAgreement
{
    /// <summary>
    /// Returns the accepted vote when the detectives agree, or <c>null</c> when the round must stay
    /// open. <paramref name="votes"/> contains only the votes of the round being resolved.
    /// </summary>
    public static AccusationVote? Accept(int detectiveCount, IReadOnlyList<AccusationVote> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        if (detectiveCount <= 0 || votes.Count == 0)
            return null;

        var distinctDetectives = votes
            .Select(vote => vote.DetectiveId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (distinctDetectives != votes.Count)
            return null; // a duplicate vote is not a valid agreement

        if (votes.Count < detectiveCount)
            return null; // a paired vote is still missing

        var target = votes[0].TargetId;
        if (votes.Any(vote => !string.Equals(vote.TargetId, target, StringComparison.Ordinal)))
            return null;

        return votes[0];
    }
}
