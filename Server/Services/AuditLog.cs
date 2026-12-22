using System.Globalization;
using System.Text;

namespace Remotely.Server.Services;

public interface IAuditLog
{
    void Write(string? organizationId, string? userName, string action, string? deviceId, string? deviceName, string? details = null);

    /// <summary>Tout le journal conservé, en CSV (UTF-8 avec BOM, pour Excel).</summary>
    byte[] Export();
}

/// <summary>
/// Qui a fait quoi sur quel poste. Un CSV par mois, à part des journaux techniques :
/// « Supprimer les journaux » n'y touche pas. Le texte des commandes n'y figure pas (il peut contenir des mots de passe).
/// </summary>
public class AuditLog : IAuditLog
{
    private const string Header = "date_utc;organisation;utilisateur;action;poste_id;poste;details";
    private static readonly TimeSpan Retention = TimeSpan.FromDays(365);

    private readonly string _directory;
    private readonly ILogger<AuditLog> _logger;
    private readonly object _lock = new();

    public AuditLog(ILogger<AuditLog> logger)
        : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AppData", "audit"), logger)
    {
    }

    public AuditLog(string directory, ILogger<AuditLog> logger)
    {
        _directory = directory;
        _logger = logger;
    }

    public void Write(string? organizationId, string? userName, string action, string? deviceId, string? deviceName, string? details = null)
    {
        try
        {
            var now = DateTime.UtcNow;
            var line = string.Join(';', new[]
            {
                now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                organizationId, userName, action, deviceId, deviceName, details
            }.Select(Escape)) + "\r\n";

            lock (_lock)
            {
                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, $"audit-{now:yyyy-MM}.csv");
                if (!File.Exists(path))
                {
                    DeleteExpired(now);
                }
                File.AppendAllText(path, line, new UTF8Encoding(false));
            }
        }
        catch (Exception ex)
        {
            // Disque plein ou dossier en lecture seule : l'action demandée continue, la trace reste dans le journal du serveur.
            _logger.LogError(ex, "Audit entry not written.  User: {userName}.  Action: {action}.  Device: {deviceId}.", userName?.Replace("\r", "").Replace("\n", " "), action, deviceId?.Replace("\r", "").Replace("\n", " "));
        }
    }

    public byte[] Export()
    {
        var result = new StringBuilder(Header).Append("\r\n");
        lock (_lock)
        {
            if (Directory.Exists(_directory))
            {
                foreach (var file in Directory.GetFiles(_directory, "audit-*.csv").Order(StringComparer.Ordinal))
                {
                    result.Append(File.ReadAllText(file));
                }
            }
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(result.ToString())];
    }

    private void DeleteExpired(DateTime now)
    {
        foreach (var file in Directory.GetFiles(_directory, "audit-*.csv"))
        {
            if (File.GetLastWriteTimeUtc(file) < now - Retention)
            {
                File.Delete(file);
            }
        }
    }

    // Les noms viennent des postes : ni ligne ajoutée, ni formule exécutée à l'ouverture dans un tableur.
    private static string Escape(string? value)
    {
        var text = (value ?? string.Empty).ReplaceLineEndings(" ");
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t')
        {
            text = "'" + text;
        }
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
