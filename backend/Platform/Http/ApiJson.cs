using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HarvestBridge.Api.Platform.Http;

public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = MakeOptions();
    private static JsonSerializerOptions MakeOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Configure(options);
        return options;
    }

    public static void Configure(JsonSerializerOptions options)
    {
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.NumberHandling = JsonNumberHandling.Strict;
        options.Converters.Add(new WholeNumberString());
        options.Converters.Add(new DecimalString());
    }

    private sealed class WholeNumberString : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var value = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit) ||
                !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                throw new JsonException("Use a digit string for identifiers and gram quantities.");
            return number;
        }
        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class DecimalString : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var value = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (value is null || value.Length is < 4 or > 20 || value[^3] != '.' ||
                !value.AsSpan()[..^3].ContainsOnlyDigits() || !value.AsSpan()[^2..].ContainsOnlyDigits() ||
                !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                throw new JsonException("Use a nonnegative decimal string with two places.");
            return amount;
        }
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("F2", CultureInfo.InvariantCulture));
    }

    private static bool ContainsOnlyDigits(this ReadOnlySpan<char> value)
    {
        foreach (var digit in value)
            if (!char.IsAsciiDigit(digit)) return false;
        return true;
    }
}
