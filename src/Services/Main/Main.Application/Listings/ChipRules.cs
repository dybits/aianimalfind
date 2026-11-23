using Main.Domain;
using Main.Domain.Listings;

namespace Main.Application.Listings;

/// <summary>The shared chip number rule of the create and edit validators: one code per kind of failure, never the input.</summary>
internal static class ChipRules
{
    public static void Check(string? chipNumber, Action<string, string> fail)
    {
        switch (ChipNumber.TryNormalize(chipNumber, out _))
        {
            case ChipCheck.Characters:
                fail("chipNumber", DomainErrorCodes.ChipNumberCharacters);
                break;
            case ChipCheck.TooLong:
                fail("chipNumber", DomainErrorCodes.ChipNumberInvalid);
                break;
        }
    }
}
