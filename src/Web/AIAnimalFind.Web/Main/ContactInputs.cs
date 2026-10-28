namespace AIAnimalFind.Web.Main;

/// <summary>
/// The bound field of the contact form (<c>Input.Consent</c>). The chosen listings are not bound by the framework: the checkboxes share one
/// name (<see cref="AttachedField"/>) and <see cref="ParseSelected"/> reads them, so a tampered value can never break the binding.
/// </summary>
public sealed class ContactAuthorInput
{
    /// <summary>The form name shared by the checkboxes of the listings to attach.</summary>
    public const string AttachedField = "attached";

    /// <summary>The consent checkbox: true when ticked, absent when not.</summary>
    public bool Consent { get; set; }

    /// <summary>The ids read from the form (see <see cref="ParseSelected"/>); filled by the page when the form is posted.</summary>
    internal IReadOnlyList<Guid> Attached { get; set; } = [];

    /// <summary>The listing ids of the posted checkboxes, in the order sent. A value that is not an id is ignored.</summary>
    internal static IReadOnlyList<Guid> ParseSelected(IEnumerable<string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var ids = new List<Guid>();
        foreach (var value in values)
        {
            if (Guid.TryParse(value, out var id) && id != Guid.Empty)
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}

/// <summary>The form of the confirm step of a contact request (accept, decline, withdraw): the antiforgery token and nothing else.</summary>
public sealed class ContactAnswerInput
{
}
