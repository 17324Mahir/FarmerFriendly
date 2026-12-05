using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Platform.Identity.Provisioning;

public static class ParticipantProvisioningCommand
{
    private const string Usage = "provision-participant --role ROLE --email EMAIL --display-name NAME [--provider-id ID]";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            Console.WriteLine("The CLI reads the initial password from a hidden prompt or one line on standard input.");
            return 0;
        }
        try
        {
            var request = Parse(args);
            var password = ReadPassword();
            await using var scope = services.CreateAsyncScope();
            var provisioner = ActivatorUtilities.CreateInstance<ParticipantProvisioner>(scope.ServiceProvider);
            var id = await provisioner.CreateAsync(request, password);
            Console.WriteLine($"Created {request.Role} account {id}.");
            return 0;
        }
        catch (ProvisioningException error)
        {
            Console.Error.WriteLine(error.Message);
        }
        catch (Exception error) when (error is SqlException or DbUpdateException or InvalidOperationException)
        {
            Console.Error.WriteLine("Account provisioning failed. Check database access, migrations, role membership and provider configuration.");
        }
        return 1;
    }

    private static VerifiedParticipant Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (args[i] is not ("--role" or "--email" or "--display-name" or "--provider-id") ||
                i + 1 >= args.Length || !values.TryAdd(args[i], args[i + 1]))
                throw new ProvisioningException(Usage);
        }
        if (!values.TryGetValue("--role", out var role) || !values.TryGetValue("--email", out var email) ||
            !values.TryGetValue("--display-name", out var name))
            throw new ProvisioningException(Usage);
        long? providerId = null;
        if (values.TryGetValue("--provider-id", out var provider))
        {
            if (!long.TryParse(provider, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                throw new ProvisioningException("Supply a positive provider ID.");
            providerId = id;
        }
        return new VerifiedParticipant(role, email, name, providerId);
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? throw new ProvisioningException("No initial password was provided on standard input.");
        Console.Error.Write("Initial password: ");
        var chars = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (chars.Length > 0) chars.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
                chars.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return chars.ToString();
    }
}
