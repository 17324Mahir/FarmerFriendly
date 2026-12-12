using System.Text.Json;
using HarvestBridge.Api.Platform.Http;

namespace HarvestBridge.IntegrationTests;

public sealed class ApiJsonTests
{
    private static readonly DateTime Instant = new(2026, 12, 13, 6, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Api_writes_UTC_for_database_timestamps_and_leaves_business_dates_unchanged()
    {
        var fromDatabase = DateTime.SpecifyKind(Instant, DateTimeKind.Unspecified);
        var payload = new
        {
            AtUtc = fromDatabase,
            Local = Instant.ToLocalTime(),
            Day = new DateOnly(2026, 12, 13)
        };

        Assert.Equal("""{"atUtc":"2026-12-13T06:30:00Z","local":"2026-12-13T06:30:00Z","day":"2026-12-13"}""",
            JsonSerializer.Serialize(payload, HttpOptions()));
        Assert.Equal("\"2026-12-13T06:30:00\"", JsonSerializer.Serialize(fromDatabase, ApiJson.Options));
    }

    [Theory]
    [InlineData("2026-12-13T06:30:00Z")]
    [InlineData("2026-12-13T12:30:00+06:00")]
    public void Api_reads_timestamps_as_UTC(string text)
    {
        var instant = JsonSerializer.Deserialize<DateTime>(JsonSerializer.Serialize(text), HttpOptions());
        Assert.Equal(Instant, instant);
        Assert.Equal(DateTimeKind.Utc, instant.Kind);
    }

    [Theory]
    [InlineData("2026-12-13")]
    [InlineData("2026-12-13T06:30:00")]
    public void Api_rejects_timestamps_without_a_timezone(string text)
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<DateTime>(JsonSerializer.Serialize(text), HttpOptions()));
    }

    private static JsonSerializerOptions HttpOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        ApiJson.Configure(options);
        return options;
    }
}
