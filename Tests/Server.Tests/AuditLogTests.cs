using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Remotely.Server.Services;
using System;
using System.IO;
using System.Text;

namespace Remotely.Server.Tests;

[TestClass]
public class AuditLogTests
{
    private string _directory = null!;
    private AuditLog _log = null!;

    [TestInitialize]
    public void Init()
    {
        _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        _log = new AuditLog(_directory, NullLogger<AuditLog>.Instance);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    [TestMethod]
    public void HostileNames_StayInTheirCell()
    {
        _log.Write("org", "admin", "Commande", "id", "=cmd|'/c calc'!A1", "a\r\nb\";c");

        var lines = Export().TrimEnd().Split("\r\n");

        Assert.HasCount(2, lines);
        StringAssert.EndsWith(lines[1], "\"org\";\"admin\";\"Commande\";\"id\";\"'=cmd|'/c calc'!A1\";\"a b\"\";c\"");
    }

    [TestMethod]
    public void NewMonth_RemovesFilesOlderThanAYear()
    {
        Directory.CreateDirectory(_directory);
        foreach (var (name, age) in new[] { ("audit-2001-01.csv", 400), ("audit-2001-02.csv", 300) })
        {
            var path = Path.Combine(_directory, name);
            File.WriteAllText(path, name + "\r\n");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-age));
        }

        _log.Write("org", "admin", "Script", "id", "poste");

        var export = Export();
        Assert.DoesNotContain("audit-2001-01", export);
        Assert.Contains("audit-2001-02", export);
        Assert.Contains("\"Script\"", export);
    }

    [TestMethod]
    public void UnwritableDirectory_DoesNotStopTheAction()
    {
        File.WriteAllText(_directory, string.Empty);
        try
        {
            _log.Write("org", "admin", "Script", "id", "poste");
        }
        finally
        {
            File.Delete(_directory);
        }
    }

    private string Export() => Encoding.UTF8.GetString(_log.Export());
}
