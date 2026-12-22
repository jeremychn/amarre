using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Agent.Services;
using Remotely.Shared.Enums;
using Remotely.Shared.Models;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Agent.Tests;

[TestClass]
public class ShellTimeoutTests
{
    internal static IConfigService Config(string? host = null)
    {
        var config = new Mock<IConfigService>();
        config.Setup(x => x.GetConnectionInfo()).Returns(new ConnectionInfo { DeviceID = "poste", Host = host });
        return config.Object;
    }

    // Shell présent sur la machine de test : CMD sous Windows, Bash ailleurs.
    private static async Task<ExternalScriptingShell> CreateShell(TimeSpan idleTimeout)
    {
        var shell = new ExternalScriptingShell(Config(), NullLogger<ExternalScriptingShell>.Instance)
        {
            IdleTimeout = idleTimeout
        };
        await (OperatingSystem.IsWindows()
            ? shell.Init(ScriptingShell.CMD, "cmd.exe", "\r\n", "test")
            : shell.Init(ScriptingShell.Bash, "bash", "\n", "test"));
        return shell;
    }

    private static string Wait(int seconds) =>
        OperatingSystem.IsWindows() ? $"ping -n {seconds + 1} 127.0.0.1 > nul" : $"sleep {seconds}";

    [TestMethod]
    public async Task CommandePlusLongueQueLInactivite_VaAuBout()
    {
        using var shell = await CreateShell(TimeSpan.FromSeconds(1));

        var result = await shell.WriteInput($"{Wait(3)}\necho termine", TimeSpan.FromSeconds(30));

        Assert.IsFalse(result.HadErrors, string.Join("\n", result.ErrorOutput!));
        Assert.IsTrue(result.StandardOutput!.Any(x => x.Trim() == "termine"));
    }

    [TestMethod]
    public async Task ShellInactif_EstFerme()
    {
        using var shell = await CreateShell(TimeSpan.FromSeconds(1));
        await shell.WriteInput("echo un", TimeSpan.FromSeconds(30));

        await Task.Delay(3000);

        Assert.IsTrue(shell.IsDisposed);
    }

    [TestMethod]
    public async Task DelaiDepasse_ResultatEnErreur()
    {
        using var shell = await CreateShell(TimeSpan.FromMinutes(1));

        var result = await shell.WriteInput(Wait(20), TimeSpan.FromSeconds(1));

        Assert.IsTrue(result.HadErrors);
        Assert.IsTrue(shell.IsDisposed);
    }

    [TestMethod]
    public async Task PsCore_DelaiDepasse_RendLaMainAvecLaSortiePartielle()
    {
        var shell = new PsCoreShell(Config(), NullLogger<PsCoreShell>.Instance);
        var sw = Stopwatch.StartNew();

        var result = await shell.WriteInput("'avant'; Start-Sleep -Seconds 60; 'apres'", TimeSpan.FromSeconds(3));

        Assert.IsTrue(sw.Elapsed < TimeSpan.FromSeconds(20));
        Assert.IsTrue(result.HadErrors);
        CollectionAssert.AreEqual(new[] { "avant" }, result.StandardOutput);
        Assert.IsTrue(shell.IsDisposed);
    }

    [TestMethod]
    public async Task PsCore_GardeSesVariablesEntreDeuxCommandes()
    {
        using var shell = new PsCoreShell(Config(), NullLogger<PsCoreShell>.Instance);
        await shell.WriteInput("$a = 40", TimeSpan.FromSeconds(30));

        var result = await shell.WriteInput("$a + 2", TimeSpan.FromSeconds(30));

        Assert.IsFalse(result.HadErrors);
        Assert.IsTrue(result.StandardOutput!.Any(x => x.Trim() == "42"));
    }
}
