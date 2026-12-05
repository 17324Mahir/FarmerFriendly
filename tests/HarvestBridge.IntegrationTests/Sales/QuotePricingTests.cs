using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class QuotePricingTests
{
    [Fact]
    public async Task Equal_half_poisha_remainders_go_to_the_lowest_request_and_lot_ids()
    {
        await using var api = new SalesApi();
        await api.Initialize();
        using var coordinator = await api.Browser("coordinator");
        var draft = await SalesWorkflowTests.CreateDraft(coordinator);
        var proposal = JsonSerializer.SerializeToNode(AppendixA.Quote)!;
        var requests = proposal["requests"]!.AsArray();
        var linesA = requests[0]!["lines"]!.AsArray();
        var linesB = requests[1]!["lines"]!.AsArray();
        // Four odd gram counts at half a poisha per gram leave two poisha to distribute.
        linesA[0]!["netG"] = "199999";
        linesA[2]!["netG"] = "150001";
        linesB[0]!["netG"] = "199999";
        linesB[1]!["netG"] = "100001";
        proposal["requests"] = new JsonArray(requests[1]!.DeepClone(), requests[0]!.DeepClone());

        var issued = await coordinator.Send(HttpMethod.Post, $"plans/{draft.Plan}/quote-rounds",
            HttpStatusCode.Created, proposal, draft.Tag);
        var bySource = new Dictionary<(string Request, string Lot), string>();
        foreach (var version in issued.Body.GetProperty("quotes").EnumerateArray())
        {
            var quote = await coordinator.Send(HttpMethod.Get,
                "quote-versions/" + version.GetProperty("quoteVersionId").GetString(), HttpStatusCode.OK);
            foreach (var line in quote.Body.GetProperty("lines").EnumerateArray())
                bySource.Add((quote.Text("requestId"), line.GetProperty("lotId").GetString()!),
                    line.GetProperty("freightShareBdt").GetString()!);
        }
        Assert.Equal("1000.00", bySource[("101", "11")]);
        Assert.Equal("750.00", bySource[("101", "12")]);
        Assert.Equal("750.01", bySource[("101", "13")]);
        Assert.Equal("999.99", bySource[("102", "11")]);
        Assert.Equal("500.00", bySource[("102", "12")]);
    }
}
