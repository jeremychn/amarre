using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Agent.Services;
using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Agent.Tests;

// Le serveur renvoie toutes les 5 minutes les exécutions sans résultat, même en cours.
[TestClass]
public class ScriptRunTests
{
    private readonly Guid _scriptId = Guid.NewGuid();
    private readonly Mock<IPsCoreShell> _shell = new();
    private HttpListener _server = null!;
    private ScriptExecutor _executor = null!;
    private int _executions;
    private int _resultsAccepted;
    private bool _acceptResults = true;
    private bool _serveScript = true;

    [TestInitialize]
    public void Init()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        // localhost : sous Windows, une autre adresse demande un compte administrateur.
        var url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();

        _server = new HttpListener();
        _server.Prefixes.Add($"{url}/");
        _server.Start();
        _ = Task.Run(Serve);

        var factory = new Mock<IScriptingShellFactory>();
        factory.Setup(x => x.GetOrCreatePsCoreShell(It.IsAny<string>())).Returns(_shell.Object);
        _executor = new ScriptExecutor(ShellTimeoutTests.Config(url), factory.Object, NullLogger<ScriptExecutor>.Instance);
    }

    [TestCleanup]
    public void Cleanup() => _server.Close();

    [TestMethod]
    public async Task ExecutionRenvoyeePendantLeScript_NEstPasRelancee()
    {
        var end = new TaskCompletionSource();
        SetupShell(end.Task);

        var first = Run(1);
        await Run(1);
        end.SetResult();
        await first;
        await Run(1);

        Assert.AreEqual(1, _executions);
        Assert.AreEqual(1, _resultsAccepted);
    }

    [TestMethod]
    public async Task ResultatRefuse_RenvoyeSansRelancerLeScript()
    {
        SetupShell(Task.CompletedTask);
        _acceptResults = false;
        await Run(1);

        _acceptResults = true;
        await Run(1);
        await Run(1);

        Assert.AreEqual(1, _executions);
        Assert.AreEqual(1, _resultsAccepted);
    }

    [TestMethod]
    public async Task ScriptNonTelecharge_ReessayeAuProchainEnvoi()
    {
        SetupShell(Task.CompletedTask);
        _serveScript = false;
        await Run(1);
        Assert.AreEqual(0, _executions);

        _serveScript = true;
        await Run(1);

        Assert.AreEqual(1, _executions);
    }

    [TestMethod]
    public async Task DeuxScripts_LUnApresLAutre()
    {
        var end = new TaskCompletionSource();
        SetupShell(end.Task);

        var both = Task.WhenAll(Run(1), Run(2));
        await Task.Delay(1000);
        Assert.AreEqual(1, _executions);

        end.SetResult();
        await both;
        Assert.AreEqual(2, _executions);
        Assert.AreEqual(2, _resultsAccepted);
    }

    private Task Run(int scriptRunId) =>
        _executor.RunScript(_scriptId, scriptRunId, "test", ScriptInputType.OneTimeScript, "jeton");

    private void SetupShell(Task end) =>
        _shell
            .Setup(x => x.WriteInput(It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .Returns(async () =>
            {
                Interlocked.Increment(ref _executions);
                await end;
                return new ScriptResultDto { DeviceID = "poste", ScriptInput = "x" };
            });

    private async Task Serve()
    {
        while (_server.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _server.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            object? body = null;
            if (context.Request.HttpMethod == "GET" && _serveScript)
            {
                body = new SavedScript { Id = _scriptId, Name = "test", Content = "x", Shell = ScriptingShell.PSCore };
            }
            else if (context.Request.HttpMethod == "POST" && _acceptResults)
            {
                Interlocked.Increment(ref _resultsAccepted);
                body = new ScriptResultResponse { Id = "resultat" };
            }

            context.Response.StatusCode = body is null ? 401 : 200;
            context.Response.ContentType = "application/json";
            if (body is not null)
            {
                await context.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(body));
            }
            context.Response.Close();
        }
    }
}
