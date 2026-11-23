namespace AiAnalysis.Domain;

/// <summary>Whether the listing reports a lost or a found animal. Stored as <c>tinyint</c>.</summary>
public enum ListingKind : byte
{
    Lost = 1,
    Found = 2,
}

/// <summary>The species of the listing (author's choice) and of a detected animal. Stored as <c>tinyint</c>.</summary>
public enum SpeciesKind : byte
{
    Dog = 1,
    Cat = 2,
    Bird = 3,
    Other = 4,
}

/// <summary>The status of a listing as far as the AI side stores one. A deleted listing has no row. Stored as <c>tinyint</c>.</summary>
public enum AiListingStatus : byte
{
    Active = 1,
    Closed = 2,
    Removed = 3,
}

/// <summary>Where a photo is in the analysis chain. Stored as <c>tinyint</c>.</summary>
public enum PhotoState : byte
{
    /// <summary>Not analysed yet (new, or the AI is switched off / the key is missing).</summary>
    Pending = 0,

    /// <summary>A final step exists for the photo in the current chain.</summary>
    Analysed = 1,

    /// <summary>Waits for a cap to reset (daily cap, per-user cap, cycles per day); <c>DeferredUntil</c> says when.</summary>
    Deferred = 2,

    /// <summary>The provider failed after the retries; one more attempt is made the next day.</summary>
    Failed = 3,

    /// <summary>Judged to show a different animal than the earlier photos: excluded from the merge (BR-12).</summary>
    DifferentAnimal = 4,
}

/// <summary>What Claude saw in a photo. Stored as <c>tinyint</c>.</summary>
public enum StepOutcome : byte
{
    Animal = 1,
    NotAnimal = 2,
    Unusable = 3,
    Unsafe = 4,
}

/// <summary>Claude's judgement whether a later photo shows the same animal as the traits so far. Stored as <c>tinyint</c>.</summary>
public enum SameAnimalVerdict : byte
{
    /// <summary>A full analysis has nothing to compare with.</summary>
    NotApplicable = 0,
    Same = 1,
    DifferentSpecies = 2,
    DifferentIndividual = 3,
    Unsure = 4,
}

/// <summary>Whether a step analysed the photo from scratch or only added to the known traits. Stored as <c>tinyint</c>.</summary>
public enum StepMode : byte
{
    Full = 1,
    Incremental = 2,
}

/// <summary>What the author of a listing is told about the analysis. Stored as <c>tinyint</c>.</summary>
public enum AnalysisState : byte
{
    Pending = 0,
    Analysing = 1,
    Analysed = 2,
    Unusable = 3,
    Failed = 4,
    Disabled = 5,

    /// <summary>The listing has a live chip match: no new model or embedding call is made (FEAT-017, ADR-0027) and no embedding exists yet.</summary>
    Held = 6,
}

/// <summary>A hint shown next to the analysis. Stored as <c>tinyint</c>.</summary>
public enum ListingNotice : byte
{
    None = 0,
    DifferentAnimalPhoto = 1,
}

/// <summary>The size of the animal. Stored as <c>tinyint</c>.</summary>
public enum AnimalSize : byte
{
    Small = 1,
    Medium = 2,
    Large = 3,
}

/// <summary>Whether the animal wears a collar. Stored as <c>tinyint</c>.</summary>
public enum CollarState : byte
{
    No = 1,
    Yes = 2,
}

/// <summary>What the context step found in the author text. Stored as <c>tinyint</c>.</summary>
public enum ContextOutcome : byte
{
    /// <summary>The model extracted facts about the animal.</summary>
    Facts = 1,

    /// <summary>The text holds no usable fact (for example only contacts, names or noise).</summary>
    NoFacts = 2,

    /// <summary>The model declined to answer (refusal); not retried for the same text.</summary>
    Declined = 3,

    /// <summary>The provider failed for good (4xx other than auth, invalid output twice); not retried for the same text.</summary>
    Failed = 4,
}
