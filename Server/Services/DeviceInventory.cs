using Remotely.Shared.Entities;
using System.Globalization;
using System.Text;

namespace Remotely.Server.Services;

/// <summary>Inventaire des postes en CSV (séparateur « ; », BOM pour Excel).</summary>
public static class DeviceInventory
{
    private const string Header =
        "nom;alias;groupe;fabricant;modele;numero_serie;processeur;memoire_go;disque_go;systeme;version_agent;adresses_mac;utilisateur;en_ligne;derniere_connexion_utc;tags";

    public static string ToCsv(IEnumerable<Device> devices, IEnumerable<DeviceGroup> groups)
    {
        var groupNames = groups.ToDictionary(x => x.ID, x => x.Name);
        var csv = new StringBuilder("\uFEFF").Append(Header).Append("\r\n");

        foreach (var device in devices.OrderBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase))
        {
            csv.AppendJoin(';', new[]
            {
                device.DeviceName,
                device.Alias,
                groupNames.GetValueOrDefault(device.DeviceGroupID ?? string.Empty),
                device.Manufacturer,
                device.Model,
                device.SerialNumber,
                device.ProcessorName,
                // Virgule décimale : le fichier s'ouvre dans un Excel français.
                device.TotalMemory.ToString("0.##", _french),
                device.TotalStorage.ToString("0.##", _french),
                device.OSDescription,
                device.AgentVersion,
                string.Join(' ', device.MacAddresses ?? []),
                device.CurrentUser,
                device.IsOnline ? "oui" : "non",
                device.LastOnline.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                device.Tags
            }.Select(Escape)).Append("\r\n");
        }
        return csv.ToString();
    }

    private static readonly NumberFormatInfo _french = new() { NumberDecimalSeparator = "," };

    // Les noms viennent des postes : ni ligne ajoutée, ni formule exécutée à l'ouverture dans un tableur.
    public static string Escape(string? value)
    {
        var text = (value ?? string.Empty).ReplaceLineEndings(" ");
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t')
        {
            text = "'" + text;
        }
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}