using ModTranslator.Domain.Models;

namespace ModTranslator.Domain.Workflow;

/// <summary>
/// Result of classifying a newly imported upstream unit against an existing branch snapshot.
/// </summary>
public sealed record UpstreamDiffOutcome(
    UpstreamDiffStatus DiffStatus,
    HitlState ResultingHitlState,
    string TargetText,
    string? PreviousSourceText);

/// <summary>
/// Implements the 4-way upstream update diff (Unchanged / SourceModified / Added / Removed).
/// </summary>
public static class UpstreamDiffClassifier
{
    #region Classification Logic

    /// <summary>
    /// Classifies an incoming source unit against a prior stored snapshot of the same stable key.
    /// </summary>
    public static UpstreamDiffOutcome ClassifyExisting(
        string incomingSourceText,
        string incomingSourceHash,
        string previousSourceText,
        string previousSourceHash,
        string existingTargetText,
        HitlState existingState)
    {
        if (string.Equals(incomingSourceHash, previousSourceHash, StringComparison.Ordinal))
        {
            return new UpstreamDiffOutcome(
                UpstreamDiffStatus.Unchanged,
                existingState,
                existingTargetText,
                null);
        }

        HitlState nextState = existingState is HitlState.Approved or HitlState.Locked or HitlState.HumanEdited or HitlState.MtSuggested
            ? HitlState.NeedsReview
            : existingState;

        return new UpstreamDiffOutcome(
            UpstreamDiffStatus.SourceModified,
            nextState,
            existingTargetText,
            previousSourceText);
    }

    #endregion
}
