using System.Globalization;
using System.Text;
using System.Text.Json;
using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation;

/// <summary>Writes a <see cref="LabelledSet"/> as the JSON <see cref="LabelledSet.Parse"/> reads (the K1 set with vectors and traits stays outside the repository).</summary>
internal static class LabelledSetWriter
{
    public static string Write(LabelledSet set)
    {
        ArgumentNullException.ThrowIfNull(set);

        var text = new StringBuilder();
        text.Append("{\n");
        if (set.TextVersion is { } version)
        {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"\"textVersion\":{version},\n"));
        }

        if (set.Reported is { } reported)
        {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"\"reported\":{{\"lostId\":\"{reported.LostId}\",\"foundId\":\"{reported.FoundId}\"}},\n"));
        }

        text.Append("\"listings\":[\n");
        text.Append(string.Join(",\n", set.Listings.Select(Listing)));
        text.Append("\n],\n\"pairs\":[\n");
        text.Append(string.Join(",\n", set.Pairs.Select(pair => string.Create(CultureInfo.InvariantCulture, $"{{\"lostId\":\"{pair.LostId}\",\"foundId\":\"{pair.FoundId}\"}}"))));
        text.Append("\n]\n}\n");
        return text.ToString();
    }

    private static string Listing(EvalListing listing)
    {
        var member = new List<string>
        {
            $"\"id\":\"{listing.Id}\"",
            $"\"type\":\"{listing.Kind}\"",
            $"\"species\":\"{listing.Species}\"",
            $"\"occurredOn\":\"{listing.OccurredOn:yyyy-MM-dd}\"",
            string.Create(CultureInfo.InvariantCulture, $"\"lat\":{listing.Location.Latitude:R}"),
            string.Create(CultureInfo.InvariantCulture, $"\"lon\":{listing.Location.Longitude:R}"),
            $"\"authorRef\":{JsonSerializer.Serialize(listing.AuthorRef)}",
            "\"vector\":[" + string.Join(',', listing.Vector.Select(value => value.ToString("R", CultureInfo.InvariantCulture))) + "]",
        };
        if (listing.Ref is not null)
        {
            member.Add($"\"ref\":{JsonSerializer.Serialize(listing.Ref)}");
        }

        if (listing.Traits is { } traits)
        {
            var colours = string.Join(',', traits.Colours.Select(colour => string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"value\":{JsonSerializer.Serialize(colour.Value)},\"confidence\":{colour.Confidence:R},\"alternative\":{(colour.IsAlternative ? "true" : "false")}}}")));
            var size = traits.Size is { } value
                ? string.Create(CultureInfo.InvariantCulture, $"\"size\":\"{value}\",\"sizeConfidence\":{traits.SizeConfidence:R},")
                : string.Empty;
            member.Add($"\"traits\":{{{size}\"colours\":[{colours}]}}");
        }

        return "{" + string.Join(',', member) + "}";
    }
}
