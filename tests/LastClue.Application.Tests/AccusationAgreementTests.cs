using LastClue.Application.Domain;
using LastClue.Application.Gameplay;

namespace LastClue.Application.Tests;

public sealed class AccusationAgreementTests
{
    [Fact]
    public void One_detective_accepts_a_single_vote()
    {
        var vote = Vote("det-1", "suspect-1");

        var accepted = AccusationAgreement.Accept(1, [vote]);

        Assert.Same(vote, accepted);
    }

    [Fact]
    public void Two_detectives_accept_matching_votes()
    {
        var accepted = AccusationAgreement.Accept(2, [Vote("det-1", "suspect-1"), Vote("det-2", "suspect-1")]);

        Assert.NotNull(accepted);
        Assert.Equal("suspect-1", accepted.TargetId);
    }

    [Fact]
    public void Two_detectives_with_different_targets_do_not_agree()
    {
        Assert.Null(AccusationAgreement.Accept(2, [Vote("det-1", "suspect-1"), Vote("det-2", "suspect-2")]));
    }

    [Fact]
    public void A_missing_partner_vote_does_not_agree()
    {
        Assert.Null(AccusationAgreement.Accept(2, [Vote("det-1", "suspect-1")]));
    }

    [Fact]
    public void No_votes_do_not_agree()
    {
        Assert.Null(AccusationAgreement.Accept(1, []));
        Assert.Null(AccusationAgreement.Accept(2, []));
    }

    [Fact]
    public void No_detectives_do_not_agree()
    {
        Assert.Null(AccusationAgreement.Accept(0, [Vote("det-1", "suspect-1")]));
    }

    [Fact]
    public void Duplicate_votes_from_one_detective_do_not_count_as_two_votes()
    {
        Assert.Null(AccusationAgreement.Accept(2, [Vote("det-1", "suspect-1"), Vote("det-1", "suspect-1")]));
    }

    private static AccusationVote Vote(string detectiveId, string targetId) => new()
    {
        GameId = Guid.NewGuid(),
        Round = 1,
        DetectiveId = detectiveId,
        TargetId = targetId,
        SubmittedAt = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc)
    };
}
