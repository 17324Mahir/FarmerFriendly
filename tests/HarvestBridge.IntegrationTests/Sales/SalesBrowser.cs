using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Sdk;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed class SalesBrowser(HttpClient client, string csrf) : IDisposable
{
    private const string Root = "/api/v1/";

    public static async Task<SalesBrowser> Open(AccountApi api, string? email, string password)
    {
        var client = api.CreateBrowser();
        try
        {
            var session = await client.GetFromJsonAsync<JsonElement>(Root + "auth/session");
            var token = session.GetProperty("csrfToken").GetString()!;
            if (email is not null)
            {
                using var login = new HttpRequestMessage(HttpMethod.Post, Root + "auth/login")
                {
                    Content = JsonContent.Create(new { email, password })
                };
                login.Headers.Add("X-CSRF-TOKEN", token);
                using var response = await client.SendAsync(login);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var signedIn = await client.GetFromJsonAsync<JsonElement>(Root + "auth/session");
                Assert.True(signedIn.GetProperty("authenticated").GetBoolean());
                token = signedIn.GetProperty("csrfToken").GetString()!;
            }
            return new SalesBrowser(client, token);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<string> RequestTag(string requestId)
    {
        var queue = await Send(HttpMethod.Get, "requests", HttpStatusCode.OK);
        return queue.Body.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("requestId").GetString() == requestId)
            .GetProperty("etag").GetString()!;
    }

    public async Task<SalesReply> Send(HttpMethod method, string path, HttpStatusCode expected,
        object? body = null, string? etag = null, Guid? key = null, HttpStatusCode? alternative = null)
    {
        using var request = new HttpRequestMessage(method, Root + path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (method != HttpMethod.Get)
        {
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        }
        if (etag is not null) request.Headers.Add("If-Match", etag);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (response.StatusCode != expected && response.StatusCode != alternative)
            throw new XunitException($"{method} /{path} expected {(int)expected}, received {(int)response.StatusCode}: {text}");

        using var json = JsonDocument.Parse(text);
        var result = json.RootElement.Clone();
        if ((int)expected >= 400)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal((int)expected, result.GetProperty("status").GetInt32());
            Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("code").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("traceId").GetString()));
        }
        return new SalesReply(result, response.Headers.ETag?.ToString(), response.StatusCode);
    }

    public async Task<string> ReadDocument(string path, string mediaType, bool download)
    {
        using var response = await client.GetAsync(Root + path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet, ignoreCase: true);
        Assert.Equal(download, response.Content.Headers.ContentDisposition?.DispositionType == "attachment");
        return await response.Content.ReadAsStringAsync();
    }

    public void Dispose() => client.Dispose();
}

internal sealed record SalesReply(JsonElement Body, string? ETag, HttpStatusCode Status)
{
    public string RequiredTag => ETag ?? throw new XunitException("Expected a response ETag.");
    public string Text(string property) => Body.GetProperty(property).GetString()!;
}
