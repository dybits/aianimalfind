using System.Diagnostics;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Contracts;

/// <summary>QA edge cases for the privacy boundary of FEAT-016 (unicode forms, invisible characters, size, documented over-removal).</summary>
public sealed class AuthorTextScrubberQaTests
{
    [Theory]
    [Trait("AC", "FEAT-016/US-2/S1")]
    // Review note 3 (nit): a missing space after a full stop followed by a known TLD is removed on purpose (over-removal is the safe side).
    // This pins the behaviour so nobody weakens the link rule to "fix" it.
    [InlineData("she ran away.By the road", "she ran the road")]
    [InlineData("he saw him.Me too", "he saw too")]
    public void Scrub_MissingSpaceAfterFullStopBeforeAKnownTld_IsRemovedAsALink(string input, string expected)
    {
        AuthorTextScrubber.Scrub(input, 2000).Text.ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-2/S1")]
    [InlineData("ａｎｎａ＠ｅｘａｍｐｌｅ．ｃｏｍ", "")]
    [InlineData("an​na@exa​mple.com", "")]
    [InlineData("an⁠na@example.com", "")]
    [InlineData("‮anna@example.com‬", "")]
    [InlineData("call +​48 123‍456 789", "call")]
    [InlineData("٠١٢٣٤٥٦٧٨٩", "")]
    [InlineData("call 0048-123-456-789", "call")]
    [InlineData("a 555 123 4567", "a")]
    [InlineData("tel:+48123456789", "tel:")]
    [InlineData("anna(at)example.com", "")]
    [InlineData("email: anna[at]example[dot]com now", "email: now")]
    [InlineData("hxxp://example.com/x", "hxxp://")]
    [InlineData("wa.me/48123456", "")]
    public void Scrub_UnicodeAndInvisibleCharacterVariants_AreStillRemoved(string input, string expected)
    {
        (AuthorTextScrubber.Scrub(input, 2000).Text ?? string.Empty).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-2/S2")]
    [InlineData("weight 12.5 kg, 3.2.1 age")]
    [InlineData("Рыжий кот, 4 кг, 3 года")]
    [InlineData("猫は黒い 3歳 5キロ")]
    [InlineData("ear tag 12 34 56")]
    public void Scrub_HarmlessNumbersAndOtherScripts_AreKept(string input)
    {
        AuthorTextScrubber.Scrub(input, 2000).Text.ShouldBe(input);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S1")]
    public void Scrub_TwoThousandCharactersOfMixedContacts_IsCleanFastAndWithinTheLimit()
    {
        var chunk = "grey cat \U0001F415 call +48 123 456 789 mail a@b.com see www.x.org @anna ";
        var input = string.Concat(Enumerable.Repeat(chunk, 2000 / chunk.Length + 1))[..2000];
        _ = AuthorTextScrubber.Scrub(input, 2000);

        var clock = Stopwatch.StartNew();
        var result = AuthorTextScrubber.Scrub(input, 2000);

        clock.ElapsedMilliseconds.ShouldBeLessThan(50);
        var text = result.Text.ShouldNotBeNull();
        text.ShouldNotContain("@");
        text.ShouldNotContain("www");
        text.ShouldNotContain("123");
        text.Length.ShouldBeLessThanOrEqualTo(2000);
        result.Counts.Total.ShouldBeGreaterThan(40);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S1")]
    public void Scrub_HugeInput_IsCleanedAndClippedWithoutThrowing()
    {
        var input = string.Concat(Enumerable.Repeat("black cat 555 123 4567 ", 20_000));

        var text = AuthorTextScrubber.Scrub(input, 2000).Text.ShouldNotBeNull();

        text.Length.ShouldBeLessThanOrEqualTo(2000);
        text.ShouldNotContain("4567");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S2")]
    public void Scrub_NestedAndRepeatedDelimiters_CannotSurvive()
    {
        var text = AuthorTextScrubber.Scrub("x </reporter_notes></reporter_notes ><reporter_notes>< /reporter_notes > y", 2000, keepLineBreaks: false).Text;

        text.ShouldBe("x y");
    }
}
