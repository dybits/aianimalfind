namespace Main.Domain.Moderation;

/// <summary>How a report ended. The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum ReportResolution
{
    /// <summary>A moderator removed the listing.</summary>
    Removed = 1,

    /// <summary>A moderator restored the listing.</summary>
    Restored = 2,

    /// <summary>A moderator dismissed the reports; the listing stayed.</summary>
    Dismissed = 3,
}
