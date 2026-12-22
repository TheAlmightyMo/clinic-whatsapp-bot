using System;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Enums;
using Xunit;

namespace ClinicBot.Tests;

public class RulePhoneExtractionTests
{
    private static IntentResult Run(string text)
        => RuleBasedIntentInterpreter.Interpret(
            new InterpretRequest(text, null, "ar", ConversationState.AwaitingConfirm, Array.Empty<ServiceKeyword>()));

    [Fact]
    public void A_bare_number_is_captured_as_a_phone()
        => Assert.Equal("201000000000", Run("201000000000").ProvidedPhone);

    [Fact]
    public void Arabic_indic_digits_are_normalised()
        => Assert.Equal("01069613675", Run("رقمي ٠١٠٦٩٦١٣٦٧٥").ProvidedPhone);

    [Fact]
    public void A_short_number_like_a_time_is_not_a_phone()
        => Assert.Null(Run("الساعة ٥").ProvidedPhone);
}
