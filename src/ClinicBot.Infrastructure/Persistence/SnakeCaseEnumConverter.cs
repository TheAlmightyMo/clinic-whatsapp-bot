using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ClinicBot.Infrastructure.Persistence;

/// <summary>
/// Stores a C# enum as snake_case / lower-case text, matching the enum values
/// listed in DATA_MODEL.md section 3 (e.g. NoShow -> "no_show", ButtonReply ->
/// "button_reply", Bot -> "bot"). ConversationState is the one enum stored with
/// its exact PascalCase name, so it uses the built-in enum-to-string converter
/// instead of this one.
/// </summary>
public sealed class SnakeCaseEnumConverter<TEnum> : ValueConverter<TEnum, string>
    where TEnum : struct, Enum
{
    public SnakeCaseEnumConverter()
        : base(value => ToSnakeCase(value), text => FromSnakeCase(text))
    {
    }

    private static string ToSnakeCase(TEnum value)
    {
        var name = value.ToString();
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    private static TEnum FromSnakeCase(string text)
    {
        // "no_show" -> "noshow" -> NoShow (case-insensitive match on the name).
        var compact = text.Replace("_", string.Empty);
        return Enum.Parse<TEnum>(compact, ignoreCase: true);
    }
}
