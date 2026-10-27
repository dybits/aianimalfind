using System.Globalization;

namespace AIAnimalFind.Web.Auth.Users;

/// <summary>What is wrong with the search text, checked before Auth is called.</summary>
internal enum UsersQueryError
{
    None,

    /// <summary>One or two characters after trimming (Auth needs at least three).</summary>
    TooShort,

    /// <summary>More than 254 characters.</summary>
    TooLong,
}

/// <summary>The role filter of the list.</summary>
internal enum UsersRoleFilter
{
    All,
    Moderator,
    Admin,
}

/// <summary>A role change the Admin asked for: grant or revoke Moderator or Admin of one user (never <c>User</c>).</summary>
/// <param name="Action">"grant" or "revoke".</param>
/// <param name="Role">"Moderator" or "Admin".</param>
/// <param name="UserId">The target.</param>
internal sealed record RoleChange(string Action, string Role, Guid UserId)
{
    internal const string Grant = "grant";
    internal const string Revoke = "revoke";

    /// <summary>The value of the <c>confirm</c> query parameter: <c>action:role:id</c>.</summary>
    public string ToConfirmValue() => string.Create(CultureInfo.InvariantCulture, $"{Action}:{Role}:{UserId:D}");

    /// <summary>
    /// Checks the three raw values (the <c>confirm</c> parameter is split by the caller, a posted form passes its hidden fields): the
    /// action and the role must match exactly (ordinal), the id must be a non-empty GUID in the usual hyphenated form.
    /// </summary>
    public static RoleChange? TryCreate(string? userId, string? action, string? role)
    {
        if (action is not (Grant or Revoke) || role is not ("Moderator" or "Admin"))
        {
            return null;
        }

        if (userId is null || userId.Length != 36 || !Guid.TryParseExact(userId, "D", out var id) || id == Guid.Empty)
        {
            return null;
        }

        return new RoleChange(action, role, id);
    }

    /// <summary>Parses <c>action:role:id</c>; anything else (extra parts, other case, a bad id, the role <c>User</c>) gives <see langword="null"/>.</summary>
    public static RoleChange? TryParseConfirm(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 80)
        {
            return null;
        }

        var parts = value.Split(':');
        return parts.Length == 3 ? TryCreate(parts[2], parts[0], parts[1]) : null;
    }
}

/// <summary>
/// The input of <c>/admin/users</c>, parsed from the raw query string and checked before any Auth call (pure, no I/O): the trimmed
/// search text, the role filter, the page (1 to 1000) and the optional confirm request.
/// </summary>
/// <param name="Q">The trimmed search text; <see langword="null"/> when empty or too long.</param>
/// <param name="Error">The problem with the search text, if any.</param>
/// <param name="Role">The role filter.</param>
/// <param name="Page">The page, clamped to 1 to 1000.</param>
/// <param name="Confirm">The change to confirm, when the link carried a valid one.</param>
internal sealed record UsersPageQuery(string? Q, UsersQueryError Error, UsersRoleFilter Role, int Page, RoleChange? Confirm)
{
    /// <summary>The shortest search text Auth accepts.</summary>
    internal const int MinQueryLength = 3;

    /// <summary>The longest search text (an email address).</summary>
    internal const int MaxQueryLength = 254;

    internal const int MaxPage = 1000;

    /// <summary>The users shown on one page.</summary>
    internal const int PageSize = 20;

    /// <summary>The path of the page.</summary>
    internal const string Path = "/admin/users";

    /// <summary>The email prefix to send to Auth: only a valid search text.</summary>
    public string? EmailPrefix => Error == UsersQueryError.None ? Q : null;

    /// <summary>The role filter as Auth wants it, or <see langword="null"/> for All.</summary>
    public string? ApiRole => Role == UsersRoleFilter.All ? null : Role.ToString();

    public static UsersPageQuery Parse(string? q, string? role, string? page, string? confirm)
    {
        var text = q?.Trim();
        string? search = null;
        var error = UsersQueryError.None;
        if (!string.IsNullOrEmpty(text))
        {
            if (text.Length > MaxQueryLength)
            {
                error = UsersQueryError.TooLong;
            }
            else
            {
                search = text;
                if (text.Length < MinQueryLength)
                {
                    error = UsersQueryError.TooShort;
                }
            }
        }

        return new UsersPageQuery(search, error, ParseRole(role), ParsePage(page), RoleChange.TryParseConfirm(confirm));
    }

    /// <summary>The query string for a link or form action (starts with <c>?</c>, empty when everything is the default); never carries <c>confirm</c> unless asked.</summary>
    public string QueryString(int? page = null, RoleChange? confirm = null)
    {
        var parts = new List<string>(4);
        if (!string.IsNullOrEmpty(Q))
        {
            parts.Add("q=" + Uri.EscapeDataString(Q));
        }

        if (Role != UsersRoleFilter.All)
        {
            parts.Add("role=" + Role);
        }

        var shown = Math.Clamp(page ?? Page, 1, MaxPage);
        if (shown > 1)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"page={shown}"));
        }

        if (confirm is not null)
        {
            parts.Add("confirm=" + Uri.EscapeDataString(confirm.ToConfirmValue()));
        }

        return parts.Count == 0 ? string.Empty : "?" + string.Join('&', parts);
    }

    /// <summary>The query string that clears the search text but keeps the role filter.</summary>
    public string ClearSearch() => Role == UsersRoleFilter.All ? string.Empty : "?role=" + Role;

    private static UsersRoleFilter ParseRole(string? role) => role switch
    {
        _ when string.Equals(role, "Moderator", StringComparison.OrdinalIgnoreCase) => UsersRoleFilter.Moderator,
        _ when string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase) => UsersRoleFilter.Admin,
        _ => UsersRoleFilter.All,
    };

    private static int ParsePage(string? page)
    {
        if (!int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return 1;
        }

        return Math.Clamp(number, 1, MaxPage);
    }
}
