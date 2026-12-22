using Remotely.Shared.Utilities;
using System.Text;

namespace Remotely.Shared.Tests;

[TestClass]
public class HardwareInfoTests
{
    [TestMethod]
    public void ParseSmbios_LitFabricantModeleSerieEtProcesseur()
    {
        var bios = Structure(0, new byte[14], "Editeur", "1.0");
        var system = Structure(1, [1, 2, 0, 3], "Fabricant X", "Modele Y ", "SERIE-123");
        var empty = Structure(32, new byte[6]);
        var processor = Structure(4, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1], "Processeur Z");
        byte[] data = [.. new byte[8], .. bios, .. system, .. empty, .. processor, .. Structure(127, [])];

        Assert.AreEqual(
            new HardwareInfo("Fabricant X", "Modele Y", "SERIE-123", "Processeur Z"),
            HardwareInfo.ParseSmbios(data));
    }

    [TestMethod]
    public void ParseSmbios_ValeursBidonOuTableTronquee_Vide()
    {
        byte[] data = [.. new byte[8], .. Structure(1, [1, 9, 0, 2], "To Be Filled By O.E.M.", "Default string")];
        var expected = new HardwareInfo("", "", "", "");

        Assert.AreEqual(expected, HardwareInfo.ParseSmbios(data));
        for (var length = 0; length < data.Length; length++)
        {
            Assert.AreEqual(expected, HardwareInfo.ParseSmbios(data.AsSpan(0, length)));
        }
    }

    private static byte[] Structure(byte type, byte[] fields, params string[] strings) =>
    [
        type, (byte)(fields.Length + 4), 0, 0, .. fields,
        .. strings.SelectMany(x => Encoding.Latin1.GetBytes(x + "\0")),
        .. new byte[strings.Length == 0 ? 2 : 1]
    ];
}