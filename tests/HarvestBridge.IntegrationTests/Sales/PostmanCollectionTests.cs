using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using HarvestBridge.BLL.Services.Sales;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class PostmanCollectionTests(ITestOutputHelper output)
{
    private sealed class NewmanTheory : TheoryAttribute
    {
        public NewmanTheory()
        {
            if (Environment.GetEnvironmentVariable("HARVESTBRIDGE_RUN_POSTMAN") != "1")
                Skip = "Enable HARVESTBRIDGE_RUN_POSTMAN with Newman on PATH to run the exported collection.";
        }
    }

    [NewmanTheory]
    [InlineData("cancel")]
    [InlineData("resolution")]
    public async Task Run_collection_against_local_Appendix_A_fixture(string scenario)
    {
        var collection = Path.Combine(RepositoryRoot(), "docs", "postman", "HarvestBridge.Mahir.postman_collection.json");
        var temporary = Directory.CreateTempSubdirectory("harvestbridge-postman-");
        try
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
            var certFile = Path.Combine(temporary.FullName, "fixture.crt");
            await File.WriteAllTextAsync(certFile, cert.ExportCertificatePem());

            await using var api = new SalesApi();
            api.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(cert)));
            await api.Initialize();
            if (scenario == "resolution")
            {
                // Supply the other module's dispatch evidence for the resolution scenario only.
                await api.Inspect(db => db.Database.ExecuteSqlRawAsync("""
                    CREATE TRIGGER FixtureDispatch AFTER INSERT ON FixtureBookings BEGIN
                      UPDATE FixtureBookings SET State='Dispatched' WHERE LineId=NEW.LineId;
                    END;
                    """));
            }
            var server = api.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses
                .Single(uri => new Uri(uri).Scheme == "https");
            var env = Path.Combine(temporary.FullName, "environment.json");
            var tags = await api.Inspect(db => db.Requests.ToDictionaryAsync(r => r.Id, r => SalesHttp.Tag(r.Version)));
            var variables = new Dictionary<string, string>
            {
                ["baseUrl"] = address, ["scenario"] = scenario, ["registerPublic"] = "true",
                ["coordinatorEmail"] = "coordinator@example.test", ["coordinatorPassword"] = SalesApi.Password,
                ["buyerAEmail"] = "buyer-a@example.test", ["buyerAPassword"] = SalesApi.Password,
                ["buyerBEmail"] = "buyer-b@example.test", ["buyerBPassword"] = SalesApi.Password,
                ["registrationEmail"] = "public-buyer@example.test", ["registrationPassword"] = SalesApi.Password,
                ["requestAETag"] = tags[AppendixA.FirstRequest],
                ["requestBETag"] = tags[AppendixA.SecondRequest],
                ["evidenceLine"] = "1", ["evidenceKind"] = "Dispatched"
            };
            await File.WriteAllTextAsync(env, JsonSerializer.Serialize(new
            {
                name = "Local Appendix A", values = variables.Select(v => new { key = v.Key, value = v.Value, enabled = true })
            }));
            var report = Path.Combine(temporary.FullName, "run.json");
            var command = new ProcessStartInfo("newman") { UseShellExecute = false };
            foreach (var arg in new[] { "run", collection, "--environment", env, "--ssl-extra-ca-certs", certFile,
                         "--reporters", "json", "--reporter-json-export", report, "--timeout-request", "15000" })
                command.ArgumentList.Add(arg);
            using var newman = Process.Start(command)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await newman.WaitForExitAsync(timeout.Token); }
            finally { if (!newman.HasExited) newman.Kill(entireProcessTree: true); }

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            var run = json.RootElement.GetProperty("run");
            var failures = run.GetProperty("failures").EnumerateArray()
                .Select(f => f.GetProperty("error").GetProperty("message").GetString()).ToArray();
            var stats = run.GetProperty("stats");
            var requests = stats.GetProperty("requests").GetProperty("total").GetInt32();
            var assertions = stats.GetProperty("assertions").GetProperty("total").GetInt32();
            output.WriteLine($"{scenario}: {requests} HTTP requests, {assertions} assertions, {failures.Length} failures");
            Assert.True(newman.ExitCode == 0 && failures.Length == 0, string.Join(Environment.NewLine, failures));
            var executed = run.GetProperty("executions").EnumerateArray()
                .Where(item => item.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object)
                .Select(item => item.GetProperty("item").GetProperty("name").GetString()).ToArray();
            Assert.Contains("Replay confirmed command", executed);
            Assert.Contains("Try another buyer’s order", executed);
            Assert.Contains("Register public buyer", executed);
            Assert.Contains(scenario == "cancel" ? "Cancel before dispatch" : "Record a resolution with handling evidence", executed);
            Assert.DoesNotContain(scenario == "resolution" ? "Cancel before dispatch" : "Record a resolution with handling evidence", executed);
        }
        finally { temporary.Delete(recursive: true); }
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "HarvestBridge.slnx"))) return folder.FullName;
        throw new InvalidOperationException("The Postman collection must be run from a FarmerFriendly checkout.");
    }
}
