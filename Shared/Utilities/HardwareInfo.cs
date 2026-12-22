using System.Runtime.InteropServices;
using System.Text;

namespace Remotely.Shared.Utilities;

/// <summary>
/// Fabricant, modèle, numéro de série et processeur du poste, lus une fois dans les tables SMBIOS (Windows)
/// ou /sys et /proc (Linux). Vides si illisibles, et sous macOS.
/// </summary>
public record HardwareInfo(string Manufacturer, string Model, string SerialNumber, string ProcessorName)
{
    private const uint SmbiosProvider = 0x52534D42; // « RSMB »

    // Textes laissés par certains fabricants de cartes mères à la place d'une vraie valeur.
    private static readonly string[] _placeholders =
        ["to be filled by o.e.m.", "default string", "system manufacturer", "system product name", "system serial number", "none", "not specified", "o.e.m."];

    private static readonly Lazy<HardwareInfo> _current = new(Read);

    public static HardwareInfo Current => _current.Value;

    private static HardwareInfo Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>Lit la réponse de GetSystemFirmwareTable : en-tête de 8 octets, puis les structures SMBIOS.</summary>
    public static HardwareInfo ParseSmbios(ReadOnlySpan<byte> data)
    {
        var info = Empty;
        var position = 8;

        // Structure : type, longueur, identifiant (2 octets), champs, puis textes terminés par 0 et un 0 final.
        while (position + 4 <= data.Length)
        {
            var type = data[position];
            var length = data[position + 1];
            if (length < 4 || position + length > data.Length)
            {
                break;
            }

            var fields = data.Slice(position, length);
            var strings = new List<string>();
            position += length;
            while (position < data.Length && data[position] != 0)
            {
                var end = data[position..].IndexOf((byte)0);
                if (end < 0)
                {
                    return info;
                }
                strings.Add(Encoding.Latin1.GetString(data.Slice(position, end)));
                position += end + 1;
            }
            // Sans aucun texte, la structure se termine par deux 0 ; sinon par un seul après le dernier texte.
            position += strings.Count == 0 ? 2 : 1;

            if (type == 1)
            {
                info = info with
                {
                    Manufacturer = GetString(fields, strings, 0x04),
                    Model = GetString(fields, strings, 0x05),
                    SerialNumber = GetString(fields, strings, 0x07)
                };
            }
            else if (type == 4 && info.ProcessorName.Length == 0)
            {
                info = info with { ProcessorName = GetString(fields, strings, 0x10) };
            }
            else if (type == 127)
            {
                break;
            }
        }
        return info;
    }

    private static string Clean(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return _placeholders.Contains(text.ToLowerInvariant()) ? string.Empty : text;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint provider, uint tableId, byte[]? buffer, uint bufferSize);

    private static string GetString(ReadOnlySpan<byte> fields, List<string> strings, int offset)
    {
        var index = offset < fields.Length ? fields[offset] : 0;
        return index > 0 && index <= strings.Count ? Clean(strings[index - 1]) : string.Empty;
    }

    private static HardwareInfo Read()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var buffer = new byte[GetSystemFirmwareTable(SmbiosProvider, 0, null, 0)];
                var written = GetSystemFirmwareTable(SmbiosProvider, 0, buffer, (uint)buffer.Length);
                return written > buffer.Length ? Empty : ParseSmbios(buffer.AsSpan(0, (int)written));
            }

            if (OperatingSystem.IsLinux())
            {
                return new HardwareInfo(
                    ReadDmi("sys_vendor"),
                    ReadDmi("product_name"),
                    ReadDmi("product_serial"),
                    Clean(File.ReadLines("/proc/cpuinfo")
                        .FirstOrDefault(x => x.StartsWith("model name"))?
                        .Split(':', 2)[1]));
            }
        }
        catch { }
        return Empty;
    }

    private static string ReadDmi(string name)
    {
        try
        {
            return Clean(File.ReadAllText($"/sys/class/dmi/id/{name}"));
        }
        catch
        {
            // Absent (Raspberry Pi, conteneur) ou réservé à root.
            return string.Empty;
        }
    }
}