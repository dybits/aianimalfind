namespace Main.Application.Listings.Matches;

/// <summary>The analysis states the matches endpoint can report.</summary>
public static class MatchAnalysisStates
{
    public const string Pending = "Pending";
    public const string Analysing = "Analysing";
    public const string Analysed = "Analysed";
    public const string Unusable = "Unusable";
    public const string Failed = "Failed";
    public const string Disabled = "Disabled";

    /// <summary>The AI side holds its analysis because of a chip match and the chip match is live: AI analysis has not started.</summary>
    public const string NotStartedChipMatch = "NotStartedChipMatch";

    /// <summary>The listing has no photo, so the AI side has nothing to analyse. Decided by Main from its own photo count, never read from the AI document.</summary>
    public const string NoPhoto = "NoPhoto";

    /// <summary>The result document could not be read; chip matches are still shown.</summary>
    public const string Unavailable = "Unavailable";

    /// <summary>The state the AI document carries while it holds its analysis.</summary>
    public const string Held = "Held";
}

/// <summary>Turns the state in the AI result document and the live chip match into the state the author sees (architecture 7.6.6). Pure.</summary>
public static class MatchStateMapper
{
    private static readonly HashSet<string> _passThrough =
    [
        MatchAnalysisStates.Pending,
        MatchAnalysisStates.Analysing,
        MatchAnalysisStates.Analysed,
        MatchAnalysisStates.Unusable,
        MatchAnalysisStates.Failed,
        MatchAnalysisStates.Disabled,
    ];

    /// <param name="documentState">The <c>analysisState</c> of the result document; <see langword="null"/> when there is no document.</param>
    /// <param name="hasLiveChipMatch">The listing has a live, not dismissed chip match.</param>
    /// <param name="documentReadable">False when the document exists but could not be read (storage failure, invalid content).</param>
    /// <param name="hasPhotos">The listing has at least one photo; with none the state is always <c>NoPhoto</c> (FEAT-031).</param>
    public static string Map(string? documentState, bool hasLiveChipMatch, bool documentReadable, bool hasPhotos)
    {
        if (!hasPhotos)
        {
            return MatchAnalysisStates.NoPhoto;
        }

        if (!documentReadable)
        {
            return MatchAnalysisStates.Unavailable;
        }

        if (hasLiveChipMatch && (documentState is null or MatchAnalysisStates.Held or MatchAnalysisStates.Pending))
        {
            return MatchAnalysisStates.NotStartedChipMatch;
        }

        if (documentState is null or MatchAnalysisStates.Held)
        {
            // No document yet, or the hold is on its way to being lifted: the analysis will start.
            return MatchAnalysisStates.Pending;
        }

        return _passThrough.Contains(documentState) ? documentState : MatchAnalysisStates.Unavailable;
    }
}
