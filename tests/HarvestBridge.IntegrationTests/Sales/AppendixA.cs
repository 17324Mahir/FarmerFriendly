namespace HarvestBridge.IntegrationTests.Sales;

internal static class AppendixA
{
    public const long FirstRequest = 101;
    public const long SecondRequest = 102;
    public const long Trip = 21;
    public const long Fare = 52;
    public const long BayDay = 71;

    public static object Draft => new { tripId = "21", requestIds = new[] { "101", "102" } };

    public static object Quote => QuoteForStay(false);

    public static object QuoteForStay(bool twoNights) => new
    {
        fareOfferId = "52",
        requests = new[]
        {
            new { requestId = "101", lines = new[]
            {
                Line("11", "200000", "220000", 10),
                Line("12", "150000", "164000", 7),
                Line("13", "150000", "166000", 8)
            }},
            new { requestId = "102", lines = new[]
            {
                Line("11", "200000", "220000", 10, "200.00", twoNights),
                Line("12", "100000", "110000", 5, "100.00", twoNights)
            }}
        }
    };

    private static object Line(string lotId, string netG, string grossG, int crates, string? storage = null, bool twoNights = false) =>
        new { lotId, netG, grossG, crates, storageDays = storage is null
            ? Array.Empty<object>() : twoNights
                ? [new { bayDayId = "70", feeBdt = "0.00" }, new { bayDayId = "71", feeBdt = storage }]
                : [new { bayDayId = "71", feeBdt = storage }] };
}
