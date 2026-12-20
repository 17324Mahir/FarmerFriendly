using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsPostmanTests(ITestOutputHelper output)
{
    private sealed class LogisticsNewmanFact : FactAttribute
    {
        public LogisticsNewmanFact()
        {
            if (Environment.GetEnvironmentVariable("HARVESTBRIDGE_RUN_AHNAF_POSTMAN") != "1")
                Skip = "Set HARVESTBRIDGE_RUN_AHNAF_POSTMAN=1 and install Newman to run the exported Logistics collection.";
        }
    }

    [LogisticsNewmanFact]
    public async Task Exported_collection_runs_against_the_real_Logistics_Marketplace_Sales_and_Settlement_services()
    {
        var root = RepositoryRoot();
        var collection = Path.Combine(root, "docs", "postman", "HarvestBridge.Ahnaf.postman_collection.json");
        var temporary = Directory.CreateTempSubdirectory("harvestbridge-logistics-postman-");

        try
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());

            using var certificate = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));

            var certificatePath = Path.Combine(temporary.FullName, "fixture.crt");
            await File.WriteAllTextAsync(certificatePath, certificate.ExportCertificatePem());

            await using var api = new LogisticsApi();
            api.UseKestrel(options =>
                options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(certificate)));

            await api.InitializeAsync();

            var server = api.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!
                .Addresses.Single(value => new Uri(value).Scheme == "https");

            var variables = new Dictionary<string, string>
            {
                ["baseUrl"] = address,
                ["transportProviderId"] = "1",
                ["storageProviderId"] = "3",
                ["cropId"] = "1",
                ["gradeId"] = "2",
                ["driverId"] = api.UserId("driver").ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["coordinatorId"] = api.UserId("coordinator").ToString(System.Globalization.CultureInfo.InvariantCulture)
            };

            foreach (var (variable, label) in new[]
            {
                ("farmer", "farmer"),
                ("buyer", "buyer"),
                ("buyerB", "buyer-b"),
                ("coordinator", "coordinator"),
                ("otherCoordinator", "other-coordinator"),
                ("transport", "transport"),
                ("otherTransport", "other-transport"),
                ("storage", "storage"),
                ("otherStorage", "other-storage"),
                ("driver", "driver"),
                ("otherDriver", "other-driver")
            })
            {
                variables[variable + "Email"] = label + "@logistics.example.test";
                variables[variable + "Password"] = LogisticsApi.Password;
            }

            var environment = Path.Combine(temporary.FullName, "environment.json");
            await File.WriteAllTextAsync(environment, JsonSerializer.Serialize(new
            {
                name = "Disposable Logistics fixture",
                values = variables.Select(v => new { key = v.Key, value = v.Value, enabled = true })
            }));

            var report = Path.Combine(temporary.FullName, "result.json");

            var command = new ProcessStartInfo(
                Environment.GetEnvironmentVariable("HARVESTBRIDGE_NEWMAN") ?? "newman")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in new[]
            {
                "run", collection,
                "--environment", environment,
                "--ssl-extra-ca-certs", certificatePath,
                "--reporters", "json",
                "--reporter-json-export", report,
                "--delay-request", "1200",
                "--timeout-request", "15000",
                "--timeout-script", "30000",
                "--bail"
            })
                command.ArgumentList.Add(argument);

            using var process = Process.Start(command)
                ?? throw new InvalidOperationException("Newman could not start.");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(7));

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }

            var processOutput = await stdout + Environment.NewLine + await stderr;

            Assert.True(File.Exists(report), "Newman did not create its report: " + processOutput);

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            var run = json.RootElement.GetProperty("run");

            var failures = run.GetProperty("failures")
                .EnumerateArray()
                .Select(failure =>
                    (failure.TryGetProperty("source", out var source) &&
                     source.TryGetProperty("name", out var name)
                        ? name.GetString() + ": "
                        : string.Empty) +
                    failure.GetProperty("error").GetProperty("message").GetString())
                .ToArray();

            var stats = run.GetProperty("stats");
            var requests = stats.GetProperty("requests").GetProperty("total").GetInt32();
            var assertions = stats.GetProperty("assertions").GetProperty("total").GetInt32();

            output.WriteLine(
                $"Logistics Postman: {requests} HTTP requests, {assertions} assertions, {failures.Length} failures.");

            Assert.True(
                process.ExitCode == 0 && failures.Length == 0,
                string.Join(Environment.NewLine, failures) + processOutput);

            Assert.True(requests >= 88 && assertions >= requests,
                "The expected workflow did not execute completely.");
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HarvestBridge.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Run this test from a FarmerFriendly checkout.");
    }
}