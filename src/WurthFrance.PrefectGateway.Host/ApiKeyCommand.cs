using System.Text.Json;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.Host;

/// <summary>
/// <c>generate-api-key --user &lt;id&gt; [--id &lt;key-id&gt;] [--name &lt;nom&gt;] [--days &lt;n&gt;]</c>
/// Affiche la clé (à remettre à l'utilisateur, une seule fois) et l'entrée à ajouter dans Gateway:ApiKeys.
/// </summary>
internal static class ApiKeyCommand
{
    public static int Run(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < args.Length; i += 2)
            options[args[i].TrimStart('-')] = args[i + 1];

        if (!options.TryGetValue("user", out var userId) || string.IsNullOrWhiteSpace(userId))
        {
            Console.Error.WriteLine("Usage : generate-api-key --user <id> [--id <key-id>] [--name <nom>] [--days <n>]");
            return 1;
        }

        var key = ApiKeyFormat.Generate();
        var entry = new
        {
            Id = options.GetValueOrDefault("id") ?? $"{userId}-{DateTime.UtcNow:yyyyMMddHHmmss}",
            UserId = userId,
            DisplayName = options.GetValueOrDefault("name") ?? userId,
            Groups = Array.Empty<string>(),
            Hash = ApiKeyFormat.Hash(key),
            ExpiresAt = options.TryGetValue("days", out var days) && int.TryParse(days, out var d)
                ? DateTimeOffset.UtcNow.AddDays(d)
                : (DateTimeOffset?)null,
        };

        Console.WriteLine("Clé API (à transmettre à l'utilisateur, elle ne sera plus affichée) :");
        Console.WriteLine();
        Console.WriteLine($"  {key}");
        Console.WriteLine();
        Console.WriteLine("Entrée à ajouter dans Gateway:ApiKeys :");
        Console.WriteLine(JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
