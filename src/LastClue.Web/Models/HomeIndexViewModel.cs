using LastClue.Application.Rooms;

namespace LastClue.Web.Models;

/// <summary>
/// P1-T4-08 — Home page model for authenticated players: an optional unfinished
/// membership (Resume card) or the create-room / join-by-code forms.
/// </summary>
public sealed record HomeIndexViewModel(ActiveMembershipDto? ActiveMembership, AvatarViewModel? Profile = null);
