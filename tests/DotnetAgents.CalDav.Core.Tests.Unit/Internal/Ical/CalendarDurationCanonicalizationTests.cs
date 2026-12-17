using DotnetAgents.CalDav.Core.Internal.Ical;
using Shouldly;
using Xunit;

namespace DotnetAgents.CalDav.Core.Tests.Unit.Internal.Ical;

public sealed class CalendarDurationCanonicalizationTests
{
    [Theory]
    [InlineData("-PT0M", "PT0S")]
    [InlineData("PT0S", "PT0S")]
    [InlineData("+PT0S", "PT0S")]
    [InlineData("-PT0H0M0S", "PT0S")]
    [InlineData("+P0D", "PT0S")]
    [InlineData("-P0W", "PT0S")]
    [InlineData("P0D", "PT0S")]
    [InlineData("PT60M", "PT1H")]
    [InlineData("PT1H", "PT1H")]
    [InlineData("PT3600S", "PT1H")]
    [InlineData("PT90M30S", "PT1H30M30S")]
    [InlineData("PT2M3S", "PT2M3S")]
    [InlineData("PT25H", "PT25H")]
    [InlineData("P1W", "P7D")]
    [InlineData("P2W", "P14D")]
    [InlineData("P01D", "P1D")]
    [InlineData("P1D", "P1D")]
    [InlineData("+P1D", "P1D")]
    [InlineData("P1DT2H3M4S", "P1DT2H3M4S")]
    [InlineData("-P1DT2H", "-P1DT2H")]
    [InlineData("-PT5M", "-PT5M")]
    [InlineData("pt0m", "PT0S")]
    [InlineData("pt1h", "PT1H")]
    [InlineData("not-a-duration", "NOT-A-DURATION")]
    [InlineData("P1W1D", "P1W1D")]
    public void Canonicalize_ProducesTheCanonicalRfcEquivalentText(
        string rawDuration,
        string expected)
    {
        CalendarDurationArithmetic.Canonicalize(rawDuration).ShouldBe(expected);
    }

    [Theory]
    [InlineData("-PT0M", "PT0S")]
    [InlineData("PT0S", "-P0D")]
    [InlineData("PT60M", "PT1H")]
    [InlineData("P1W", "P7D")]
    public void Canonicalize_AgreesForSemanticallyEquivalentSpellings(string first, string second)
    {
        CalendarDurationArithmetic.Canonicalize(first)
            .ShouldBe(CalendarDurationArithmetic.Canonicalize(second));
    }
}
