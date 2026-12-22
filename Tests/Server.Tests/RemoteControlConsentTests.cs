using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Hubs;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Enums;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Primitives;
using Remotely.Shared.Services;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

// Vrais hubs du client de bureau et du lecteur ; seul l'agent est simulé (on compte les ordres de relance).
[TestClass]
public class RemoteControlConsentTests
{
    private const string AccessKey = "cle";
    private readonly ConcurrentQueue<DateTimeOffset> _relaunches = new();
    private readonly ConcurrentQueue<string> _viewerMessages = new();
    private readonly RemoteControlSession _session = new()
    {
        UnattendedSessionId = Guid.NewGuid(),
        AccessKey = AccessKey,
        AgentConnectionId = "agent",
        DeviceId = "poste",
        Mode = RemoteControlMode.Unattended,
    };
    private WebApplication _app = null!;
    private string _url = null!;

    [TestInitialize]
    public async Task Init()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var dataService = new Mock<IDataService>();
        dataService
            .Setup(x => x.GetSettings())
            .ReturnsAsync(new SettingsModel { RemoteControlRequiresAuthentication = false });

        var agent = new Mock<IAgentHubClient>();
        agent
            .Setup(x => x.RestartScreenCaster(
                It.IsAny<string[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(() =>
            {
                _relaunches.Enqueue(DateTimeOffset.Now);
                return Task.CompletedTask;
            });
        var agentClients = Mock.Of<IHubClients<IAgentHubClient>>(x => x.Client(It.IsAny<string>()) == agent.Object);
        string? agentConnectionId = "agent";
        var agentCache = new Mock<IAgentHubSessionCache>();
        agentCache.Setup(x => x.TryGetConnectionId(It.IsAny<string>(), out agentConnectionId)).Returns(true);

        builder.Services.AddSignalR();
        builder.Services.AddSingleton(dataService.Object);
        builder.Services.AddSingleton(Mock.Of<IHubContext<AgentHub, IAgentHubClient>>(x => x.Clients == agentClients));
        builder.Services.AddSingleton(agentCache.Object);
        builder.Services.AddSingleton<IRemoteControlSessionCache, RemoteControlSessionCache>();
        builder.Services.AddSingleton<IDesktopStreamCache, DesktopStreamCache>();
        builder.Services.AddSingleton<ISystemTime, SystemTime>();
        builder.Services.AddSingleton<IOtpProvider, OtpProvider>();
        builder.Services.AddSingleton(Mock.Of<ISessionRecordingSink>());
        builder.Services.AddSingleton(Mock.Of<IAuditLog>());
        builder.Services.AddHostedService<RemoteControlSessionReconnector>();

        _app = builder.Build();
        _app.MapHub<DesktopHub>("/desktop");
        _app.MapHub<ViewerHub>("/viewer");
        await _app.StartAsync();
        _url = _app.Urls.First();
        Cache.AddOrUpdate($"{_session.UnattendedSessionId}", _session);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private IRemoteControlSessionCache Cache => _app.Services.GetRequiredService<IRemoteControlSessionCache>();

    // L'utilisateur prend son temps : la demande reste à l'écran, le client n'est pas relancé par-dessus.
    [TestMethod]
    public async Task AccordEnAttente_PasDeRelance()
    {
        _session.RequireConsent = true;
        await using var desktop = await ConnectDesktop(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(22));
            return PromptForAccessResult.Accepted;
        });
        await using var viewer = await ConnectViewer();

        var result = await RequestScreenCast(viewer);

        Assert.IsTrue(result.IsSuccess, result.Reason);
        Assert.IsEmpty(_relaunches);
        Assert.IsFalse(_session.RequireConsent);
    }

    [TestMethod]
    public async Task ClientPlante_AccordDonne_Relance()
    {
        var desktop = await ConnectDesktop(() => Task.FromResult(PromptForAccessResult.Accepted));
        await using var viewer = await ConnectViewer();
        Assert.IsTrue((await RequestScreenCast(viewer)).IsSuccess);

        await desktop.DisposeAsync();
        await Task.Delay(1000);

        Assert.HasCount(1, _relaunches);
        Assert.Contains("Reconnecting", _viewerMessages);
        Assert.IsTrue(Cache.TryGetValue($"{_session.UnattendedSessionId}", out _));
    }

    [TestMethod]
    public async Task ClientPlante_AccordEnAttente_LecteurPrevenu_PasDeRelance()
    {
        _session.RequireConsent = true;
        var desktop = await ConnectDesktop(() => new TaskCompletionSource<PromptForAccessResult>().Task);
        await using var viewer = await ConnectViewer();
        var request = RequestScreenCast(viewer);
        await Task.Delay(500);

        await desktop.DisposeAsync();
        await Task.WhenAny(request, Task.Delay(5000));
        await Task.Delay(500);

        // La demande du lecteur se termine, elle ne reste pas suspendue.
        Assert.IsTrue(request.IsCompleted);
        Assert.IsEmpty(_relaunches);
        Assert.Contains("ScreenCasterDisconnected", _viewerMessages);
        Assert.IsFalse(Cache.TryGetValue($"{_session.UnattendedSessionId}", out _));
        _ = request.Exception;
    }

    private async Task<HubConnection> ConnectDesktop(Func<Task<PromptForAccessResult>> prompt)
    {
        var desktop = new HubConnectionBuilder().WithUrl($"{_url}/desktop").Build();
        desktop.On<RemoteControlAccessRequest, PromptForAccessResult>("PromptForAccess", _ => prompt());
        await desktop.StartAsync();
        await desktop.InvokeAsync("ReceiveUnattendedSessionInfo", _session.UnattendedSessionId, AccessKey, "poste", "tech", "org");
        await desktop.InvokeAsync("NotifyRequesterUnattendedReady");
        return desktop;
    }

    private async Task<HubConnection> ConnectViewer()
    {
        var viewer = new HubConnectionBuilder().WithUrl($"{_url}/viewer").Build();
        foreach (var message in new[] { "Reconnecting", "ScreenCasterDisconnected" })
        {
            viewer.On(message, () => _viewerMessages.Enqueue(message));
        }
        await viewer.StartAsync();
        return viewer;
    }

    private Task<Result> RequestScreenCast(HubConnection viewer) =>
        viewer.InvokeAsync<Result>("SendScreenCastRequestToDevice", $"{_session.UnattendedSessionId}", AccessKey, "tech");
}
