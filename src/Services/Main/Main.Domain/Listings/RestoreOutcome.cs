namespace Main.Domain.Listings;

/// <summary>What a restore did: the status the listing came back with, and whether the author's Active cap turned an Active restore into Closed.</summary>
/// <param name="Result">Active or Closed.</param>
/// <param name="ActiveLimitApplied">True when the listing was Active before the removal but the author already had the maximum of Active listings.</param>
public readonly record struct RestoreOutcome(ListingStatus Result, bool ActiveLimitApplied);
