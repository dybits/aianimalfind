namespace Main.Domain.Moderation;

/// <summary>What a moderator did (the audit trail). The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum ModerationActionKind
{
    /// <summary>The listing was removed.</summary>
    Removed = 1,

    /// <summary>The listing was restored.</summary>
    Restored = 2,

    /// <summary>The open reports of the listing were dismissed.</summary>
    ReportsDismissed = 3,
}
