using Privon.Detection;

namespace Privon.Detection.Tests;

// PRIVON 0.6.1 (B4). SYNTHETIC values only; the expected values were fixed before the change.
//  * An e-mail address followed at once by a phone number was rejected as a whole and stayed in clear while the number was replaced.
//  * A soft hyphen (U+00AD) or a word joiner (U+2060) inside a value hid it, although neither is shown.
public sealed class EmailGluedToPhoneAndInvisibleCharacterTests
{
    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    private static List<(PiiType Type, string Value)> Found(string text) =>
        Pipeline.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(c => (c.PiiType, text.Substring(c.Span.Start, c.Span.Length))).ToList();

    [Theory]
    [InlineData("kim@example.com010-1234-5678", "kim@example.com", "010-1234-5678")]
    [InlineData("kim@example.com01012345678", "kim@example.com", "01012345678")]
    [InlineData("kim@example.co.kr02-123-4567", "kim@example.co.kr", "02-123-4567")]
    public void AnAddressFollowedByAKoreanPhoneNumberIsReadAsBoth(string text, string email, string phone) =>
        Assert.Equal([(PiiType.Email, email), (PiiType.Phone, phone)], Found(text));

    [Fact]
    public void TheSameHoldsBehindALabel() =>
        Assert.Equal(
            [(PiiType.Email, "abc@test.example"), (PiiType.Phone, "010-1234-5678")],
            Found("email:abc@test.example010-1234-5678 확인"));

    // Unchanged: digits that are no phone number still spoil the address, as they did.
    [Theory]
    [InlineData("kim@example.com2")]
    [InlineData("kim@example.com123456")]
    [InlineData("kim@example.com0101234")]
    public void OtherDigitsAfterAnAddressAreAsBefore(string text) => Assert.Empty(Found(text));

    [Theory]
    [InlineData("010-1234\u00AD-5678", PiiType.Phone)]
    [InlineData("010-1234\u2060-5678", PiiType.Phone)]
    [InlineData("kim@exam\u00ADple.com", PiiType.Email)]
    [InlineData("kim\u2060@example.com", PiiType.Email)]
    [InlineData("900101-\u20601234567", PiiType.ResidentRegistrationNumber)]
    [InlineData("4111 1111\u00AD 1111 1111", PiiType.CardNumber)]
    public void AnInvisibleCharacterDoesNotHideAValue(string text, PiiType type) => Assert.Equal([(type, text)], Found(text));
}
