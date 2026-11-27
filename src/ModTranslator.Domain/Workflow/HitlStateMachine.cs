using ModTranslator.Domain.Models;

namespace ModTranslator.Domain.Workflow;

/// <summary>
/// Enforces valid 6-state HITL editorial transitions and immutability invariants.
/// </summary>
public static class HitlStateMachine
{
    #region Transition Validation

    /// <summary>
    /// Validates whether an actor can transition a unit from <paramref name="current"/> to <paramref name="next"/>.
    /// </summary>
    public static bool CanTransition(
        HitlState current,
        HitlState next,
        ActorKind actor,
        QaSeverity qaSeverity,
        PexSafetyTier pexTier)
    {
        if (pexTier == PexSafetyTier.Tier3StructuralLocked && actor != ActorKind.UpstreamDiff)
            return false;

        if (actor == ActorKind.AiGateway)
            return false;

        if (next == HitlState.Approved && qaSeverity == QaSeverity.Error)
            return false;

        if (current == HitlState.Locked && next != HitlState.Locked && next != HitlState.NeedsReview && actor != ActorKind.Human)
            return false;

        return current != next || actor == ActorKind.Human;
    }

    /// <summary>
    /// Computes the resulting HITL state after a human saves target text edits.
    /// </summary>
    public static HitlState ResolveStateAfterHumanEdit(HitlState current, string targetText, bool approveImmediately, QaSeverity qaSeverity)
    {
        if (string.IsNullOrWhiteSpace(targetText))
            return HitlState.Untranslated;

        if (approveImmediately && qaSeverity != QaSeverity.Error)
            return HitlState.Approved;

        return current == HitlState.Locked ? HitlState.Locked : HitlState.HumanEdited;
    }

    #endregion
}
