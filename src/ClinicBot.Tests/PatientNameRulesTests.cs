using ClinicBot.Domain.Conversation;
using Xunit;

namespace ClinicBot.Tests;

public class PatientNameRulesTests
{
    [Theory]
    [InlineData("Mahmood Mido", true)]
    [InlineData("محمود ميدو", true)]
    [InlineData("Dr. Omar", true)]
    [InlineData("Mahmood_Mido25", false)] // a handle, not a name
    [InlineData("user123", false)]
    [InlineData("😀🦷", false)]
    [InlineData("A", false)]              // too short
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Validates_whether_a_profile_name_looks_real(string? name, bool expected)
        => Assert.Equal(expected, PatientNameRules.LooksLikeReal(name));
}
