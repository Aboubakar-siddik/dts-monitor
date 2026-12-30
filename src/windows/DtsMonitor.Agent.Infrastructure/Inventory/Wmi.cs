using System.Globalization;
using System.Management;

namespace DtsMonitor.Agent.Infrastructure.Inventory;

/// <summary>Requêtes WMI en lecture seule, avec délai maximal et libération des objets.</summary>
internal static class Wmi
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Exécute une requête et retourne les propriétés demandées de chaque objet.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string scopePath, string className, IReadOnlyList<string> properties, CancellationToken cancellationToken)
    {
        var scope = new ManagementScope(scopePath, new ConnectionOptions { Timeout = Timeout });
        var query = new SelectQuery(className, condition: null, properties.ToArray());
        var options = new System.Management.EnumerationOptions { Timeout = Timeout, ReturnImmediately = true, Rewindable = false };
        using var searcher = new ManagementObjectSearcher(scope, query, options);
        using var collection = searcher.Get();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var item in collection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (item)
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in properties)
                {
                    row[property] = item[property];
                }

                rows.Add(row);
            }
        }

        return rows;
    }

    public static string? Text(this IReadOnlyDictionary<string, object?> row, string property) =>
        row.TryGetValue(property, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;

    public static long? Integer(this IReadOnlyDictionary<string, object?> row, string property)
    {
        if (!row.TryGetValue(property, out var value) || value is null)
        {
            return null;
        }

        try
        {
            var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return number is >= 0 and <= long.MaxValue ? (long)number : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Convertit une date WMI (format DMTF) en date ISO 8601 UTC.</summary>
    public static string? Date(this IReadOnlyDictionary<string, object?> row, string property)
    {
        var text = row.Text(property);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return ManagementDateTimeConverter.ToDateTime(text).ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
