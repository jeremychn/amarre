using Remotely.Server.Hubs;
using Remotely.Server.Services;
using Bitbound.SimpleMessenger;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Shared.Extensions;
using Remotely.Shared.Helpers;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class AgentHubTests
{
    private TestData _testData = null!;
    private IDataService _dataService = null!;
    private readonly RefusedAgentStore _refusedAgents = new();

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_BannedByName()
    {
        var circuitManager = new Mock<ICircuitManager>();
        var circuitConnection = new Mock<ICircuitConnection>();
        circuitManager.Setup(x => x.Connections).Returns(new[] { circuitConnection.Object });
        circuitConnection.Setup(x => x.User).Returns(_testData.Org1Admin1);
        var viewerHub = new Mock<IHubContext<ViewerHub>>();
        var expiringTokenService = new Mock<IExpiringTokenService>();
        var serviceSessionCache = new Mock<IAgentHubSessionCache>();
        var remoteControlSessions = new Mock<IRemoteControlSessionCache>();
        var messenger = new Mock<IMessenger>();
        var logger = new Mock<ILogger<AgentHub>>();

        var settings = await _dataService.GetSettings();
        settings.BannedDevices = [_testData.Org1Device1.DeviceName!];
        await _dataService.SaveSettings(settings);

        var hub = new AgentHub(
            _dataService,
            serviceSessionCache.Object,
            viewerHub.Object,
            circuitManager.Object,
            expiringTokenService.Object,
            remoteControlSessions.Object,
            messenger.Object,
            new RefusedAgentStore(),
            logger.Object);

        var hubClients = new Mock<IHubCallerClients<IAgentHubClient>>();
        var caller = new Mock<IAgentHubClient>();
        hubClients.Setup(x => x.Caller).Returns(caller.Object);
        hub.Clients = hubClients.Object;

        var result = await hub.DeviceCameOnline(_testData.Org1Device1.ToDto());
        Assert.IsFalse(result);
        hubClients.Verify(x => x.Caller, Times.Once);
        caller.Verify(x => x.UninstallAgent(), Times.Once);
    }

    // L'URL publique ne sert qu'aux liens : l'agent ne la reçoit jamais (pas de migration).
    [TestMethod]
    [DoNotParallelize]
    public async Task GetServerUrl_IgnoreUrlPublique()
    {
        var settings = await _dataService.GetSettings();
        settings.ServerUrl = string.Empty;
        settings.PublicUrl = "https://amarre.example";
        await _dataService.SaveSettings(settings);

        var hub = new AgentHub(
            _dataService,
            new Mock<IAgentHubSessionCache>().Object,
            new Mock<IHubContext<ViewerHub>>().Object,
            new Mock<ICircuitManager>().Object,
            new Mock<IExpiringTokenService>().Object,
            new Mock<IRemoteControlSessionCache>().Object,
            new Mock<IMessenger>().Object,
            _refusedAgents,
            new Mock<ILogger<AgentHub>>().Object);

        Assert.AreEqual(string.Empty, await hub.GetServerUrl());
    }

    // TODO: Checking of device ban should be pulled out into
    // a separate service that's better testable.
    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_BannedById()
    {
        var circuitManager = new Mock<ICircuitManager>();
        var circuitConnection = new Mock<ICircuitConnection>();
        circuitManager.Setup(x => x.Connections).Returns(new[] { circuitConnection.Object });
        circuitConnection.Setup(x => x.User).Returns(_testData.Org1Admin1);
        var viewerHub = new Mock<IHubContext<ViewerHub>>();
        var expiringTokenService = new Mock<IExpiringTokenService>();
        var serviceSessionCache = new Mock<IAgentHubSessionCache>();
        var remoteControlSessions = new Mock<IRemoteControlSessionCache>();
        var messenger = new Mock<IMessenger>();
        var logger = new Mock<ILogger<AgentHub>>();


        var settings = await _dataService.GetSettings();
        settings.BannedDevices = [$"{_testData.Org1Device1.ID}"];
        await _dataService.SaveSettings(settings);

        var hub = new AgentHub(
            _dataService,
            serviceSessionCache.Object,
            viewerHub.Object,
            circuitManager.Object,
            expiringTokenService.Object,
            remoteControlSessions.Object,
            messenger.Object,
            new RefusedAgentStore(),
            logger.Object);

        var hubClients = new Mock<IHubCallerClients<IAgentHubClient>>();
        var caller = new Mock<IAgentHubClient>();
        hubClients.Setup(x => x.Caller).Returns(caller.Object);
        hub.Clients = hubClients.Object;

        var result = await hub.DeviceCameOnline(_testData.Org1Device1.ToDto());
        Assert.IsFalse(result);
        hubClients.Verify(x => x.Caller, Times.Once);
        caller.Verify(x => x.UninstallAgent(), Times.Once);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_DeviceIdEnDouble_NouvelIdDemande()
    {
        var circuitManager = new Mock<ICircuitManager>();
        var sessionCache = new AgentHubSessionCache();
        var connected = _testData.Org1Device1;
        connected.HardwareId = "11111111-2222-3333-4444-555555555555";
        sessionCache.AddOrUpdateByConnectionId("connexion-poste-a", connected);

        var hub = new AgentHub(
            _dataService,
            sessionCache,
            new Mock<IHubContext<ViewerHub>>().Object,
            circuitManager.Object,
            new Mock<IExpiringTokenService>().Object,
            new Mock<IRemoteControlSessionCache>().Object,
            new Mock<IMessenger>().Object,
            _refusedAgents,
            new Mock<ILogger<AgentHub>>().Object);

        var context = new Mock<HubCallerContext>();
        context.Setup(x => x.ConnectionId).Returns("connexion-clone");
        context.Setup(x => x.Features).Returns(new FeatureCollection());
        context.Setup(x => x.Items).Returns(new Dictionary<object, object?>());
        hub.Context = context.Object;
        var hubClients = new Mock<IHubCallerClients<IAgentHubClient>>();
        var caller = new Mock<IAgentHubClient>();
        hubClients.Setup(x => x.Caller).Returns(caller.Object);
        hub.Clients = hubClients.Object;

        var clone = connected.ToDto();
        clone.DeviceName = connected.DeviceName!; // même nom : seul l'UUID distingue
        clone.HardwareId = "4c4c4544-0035-3010-8052-b4c04f4a4d32";

        Assert.IsFalse(await hub.DeviceCameOnline(clone));
        caller.Verify(x => x.DeviceIdConflict(), Times.Once);
        Assert.IsTrue(sessionCache.TryGetConnectionId(connected.ID, out var connectionId));
        Assert.AreEqual("connexion-poste-a", connectionId);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_DeviceIdEnDouble_AncienAgentAccepteCommeAvant()
    {
        var sessionCache = new AgentHubSessionCache();
        var connected = _testData.Org1Device1;
        sessionCache.AddOrUpdateByConnectionId("connexion-poste-a", connected);

        var logger = new Mock<ILogger<AgentHub>>();
        var hub = new AgentHub(
            _dataService,
            sessionCache,
            new Mock<IHubContext<ViewerHub>>().Object,
            Mock.Of<ICircuitManager>(x => x.Connections == Array.Empty<ICircuitConnection>()),
            new Mock<IExpiringTokenService>().Object,
            new Mock<IRemoteControlSessionCache>().Object,
            new Mock<IMessenger>().Object,
            _refusedAgents,
            logger.Object);

        var context = new Mock<HubCallerContext>();
        context.Setup(x => x.ConnectionId).Returns("connexion-ancien-clone");
        context.Setup(x => x.Features).Returns(new FeatureCollection());
        context.Setup(x => x.Items).Returns(new Dictionary<object, object?>());
        hub.Context = context.Object;
        var hubClients = new Mock<IHubCallerClients<IAgentHubClient>>();
        var caller = new Mock<IAgentHubClient>();
        hubClients.Setup(x => x.Caller).Returns(caller.Object);
        hub.Clients = hubClients.Object;

        var oldClone = connected.ToDto();
        oldClone.DeviceName = "POSTE-CLONE"; // pas d'UUID : agent d'avant le correctif
        oldClone.Drives = []; // un vrai agent envoie toujours ses disques

        var result = await hub.DeviceCameOnline(oldClone);
        Assert.IsTrue(result, string.Join(" | ", logger.Invocations.Select(x => string.Join(" ; ", x.Arguments))));
        caller.Verify(x => x.DeviceIdConflict(), Times.Never);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_JetonAgent()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "jeton-du-poste");

        Task<bool> Connect(string agentVersion, string token)
        {
            var dto = device.ToDto();
            dto.AgentVersion = agentVersion;
            dto.ServerVerificationToken = token;
            return CreateHub(new AgentHubSessionCache(), out _).DeviceCameOnline(dto);
        }

        // Jeton en base : plus d'exception pour un ancien agent sans jeton, quelle que soit la version en base.
        await SetAgentVersion(device.ID, "2026.10.15.1721");
        Assert.IsFalse(await Connect("2026.10.15.1721", ""));
        Assert.IsFalse(await Connect("1.16", "faux"));

        await SetAgentVersion(device.ID, "1.16.0.0");
        Assert.IsFalse(await Connect("2026.10.15.1721", ""));
        Assert.IsFalse(await Connect("1.16.0.0", "faux"));
        // Agents 1.16 à 1.18 : le jeton en clair n'est plus admis, seule la preuve sur le défi passe.
        Assert.IsFalse(await Connect("1.16.0.0", "jeton-du-poste"));

        var hub = CreateHub(new AgentHubSessionCache(), out _);
        var dto = device.ToDto();
        dto.AgentVersion = "1.21.0.0";
        dto.ServerVerificationToken = AgentTokenProof.FromAgent("jeton-du-poste", hub.GetAgentChallenge());
        Assert.IsTrue(await hub.DeviceCameOnline(dto));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_PreuveSurDefi()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "jeton-du-poste");
        await SetAgentVersion(device.ID, "1.19.0.0");

        var hub = CreateHub(new AgentHubSessionCache(), out _);
        var dto = device.ToDto();
        dto.AgentVersion = "1.19.0.0";
        dto.ServerVerificationToken = AgentTokenProof.FromAgent("jeton-du-poste", hub.GetAgentChallenge());
        Assert.IsTrue(await hub.DeviceCameOnline(dto));

        // Le serveur prouve qu'il connaît le jeton sans le renvoyer.
        Assert.AreEqual(AgentTokenProof.FromServer("jeton-du-poste", "defi-agent"), hub.ProveServer("defi-agent"));

        // Une preuve interceptée ne sert pas deux fois : le défi est à usage unique.
        Assert.IsFalse(await hub.DeviceCameOnline(dto));
        var other = CreateHub(new AgentHubSessionCache(), out _);
        other.GetAgentChallenge();
        Assert.IsFalse(await other.DeviceCameOnline(dto));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceHeartbeat_SansEnregistrement_Ignore()
    {
        var hub = CreateHub(new AgentHubSessionCache(), out _);
        var dto = _testData.Org1Device1.ToDto();
        dto.DeviceName = "IMPOSTEUR";
        dto.Drives = [];

        await hub.DeviceHeartbeat(dto);

        var stored = await _dataService.GetDevice(dto.ID);
        Assert.AreNotEqual("IMPOSTEUR", stored.Value?.DeviceName);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task SetServerVerificationToken_NeRemplacePasUnJetonPose()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        var hub = CreateHub(new AgentHubSessionCache(), out _);
        var dto = device.ToDto();
        dto.ServerVerificationToken = "";
        Assert.IsTrue(await hub.DeviceCameOnline(dto));

        hub.SetServerVerificationToken("premier");
        Assert.ThrowsExactly<HubException>(() => hub.SetServerVerificationToken("imposteur"));

        Assert.AreEqual("premier", (await _dataService.GetDevice(device.ID)).Value?.ServerVerificationToken);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_PosteSansJetonAutreOrganisation_Refuse()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        var dto = device.ToDto();
        dto.ServerVerificationToken = "";
        dto.OrganizationID = _testData.Org2Id;

        Assert.IsFalse(await CreateHub(new AgentHubSessionCache(), out _).DeviceCameOnline(dto));
        Assert.AreEqual(_testData.Org1Id, (await _dataService.GetDevice(device.ID)).Value?.OrganizationID);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_AncienAgentSansJeton_RefuseEtJetonGarde()
    {
        // Poste enrôlé, ancien agent daté en base : l'exception qui l'admettait sans jeton (et le laissait
        // poser un nouveau jeton) est retirée.
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "ancien-jeton");
        await SetAgentVersion(device.ID, "2026.10.19.1707");

        var hub = CreateHub(new AgentHubSessionCache(), out _);
        var dto = device.ToDto();
        dto.AgentVersion = "2026.10.19.1707";
        dto.ServerVerificationToken = "";
        Assert.IsFalse(await hub.DeviceCameOnline(dto));

        Assert.ThrowsExactly<HubException>(() => hub.SetServerVerificationToken("imposteur"));
        Assert.AreEqual("ancien-jeton", (await _dataService.GetDevice(device.ID)).Value?.ServerVerificationToken);

        // Le vrai poste, à jour, passe avec sa preuve.
        var next = CreateHub(new AgentHubSessionCache(), out _);
        dto.AgentVersion = "1.21.0.0";
        dto.ServerVerificationToken = AgentTokenProof.FromAgent("ancien-jeton", next.GetAgentChallenge());
        Assert.IsTrue(await next.DeviceCameOnline(dto));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_PosteSupprimePuisReinstalle_Enrole()
    {
        // Poste réinstallé (jeton perdu) : refusé, puis accepté une fois l'appareil supprimé dans l'interface.
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "jeton-perdu");

        var dto = device.ToDto();
        dto.AgentVersion = "1.24.0.0";
        dto.ServerVerificationToken = "";
        Assert.IsFalse(await CreateHub(new AgentHubSessionCache(), out _).DeviceCameOnline(dto));

        _dataService.RemoveDevices([device.ID]);

        var hub = CreateHub(new AgentHubSessionCache(), out _);
        Assert.IsTrue(await hub.DeviceCameOnline(dto));
        hub.SetServerVerificationToken("nouveau-jeton");
        Assert.AreEqual("nouveau-jeton", (await _dataService.GetDevice(device.ID)).Value?.ServerVerificationToken);
    }

    // Fiche supprimée alors que l'agent garde son jeton : il refuse le serveur. Autorisé par un administrateur,
    // il revient une fois sous un nouvel ID, même quand le secret d'enrôlement est exigé et qu'il ne l'a pas.
    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_FicheSupprimee_RecuperableAvecAccord()
    {
        var settings = await _dataService.GetSettings();
        settings.RequireEnrollmentSecret = true;
        await _dataService.SaveSettings(settings);
        var dto = _testData.Org1Device1.ToDto();
        dto.Drives = [];
        dto.HardwareId = "UUID-1";
        dto.EnrollmentSecret = "";
        _dataService.RemoveDevices([dto.ID]);

        async Task<(bool Accepted, bool NewIdOrdered)> Connect(string? token, string? newToken = null)
        {
            var hub = CreateHub(new AgentHubSessionCache(), out var caller);
            dto.ServerVerificationToken = token is null ? "" : AgentTokenProof.FromAgent(token, hub.GetAgentChallenge());
            var accepted = await hub.DeviceCameOnline(dto);
            if (newToken is not null)
            {
                hub.SetServerVerificationToken(newToken);
            }
            return (accepted, caller.Invocations.Any(x => x.Method.Name == nameof(IAgentHubClient.DeviceIdConflict)));
        }

        // Sans accord : refusé et listé, aucun ordre envoyé.
        Assert.AreEqual((false, false), await Connect("jeton-perdu"));
        var refused = _refusedAgents.GetAll(_testData.Org1Id).Single();
        Assert.AreEqual(AgentRefusal.UnknownToken, refused.Reason);
        Assert.IsEmpty(_refusedAgents.GetAll(_testData.Org2Id));
        Assert.IsFalse(_refusedAgents.Authorize(dto.ID, _testData.Org2Id));

        Assert.IsTrue(_refusedAgents.Authorize(dto.ID, _testData.Org1Id));
        Assert.AreEqual((false, true), await Connect("jeton-perdu"));
        // L'agent s'annonce parfois deux fois de suite : l'ancien ID ne doit pas consommer l'accord.
        Assert.AreEqual((false, false), await Connect("jeton-perdu"));

        // L'agent a tiré un nouvel ID et oublié son jeton. Un autre matériel ne profite pas de l'accord.
        dto.ID = Guid.NewGuid().ToString();
        dto.HardwareId = "UUID-2";
        Assert.AreEqual((false, false), await Connect(null));
        dto.HardwareId = "UUID-1";
        // Coupé avant d'avoir posé son jeton : il peut recommencer.
        Assert.AreEqual((true, false), await Connect(null));
        Assert.AreEqual((true, false), await Connect(null, "nouveau-jeton"));

        // Jeton perdu en route (agent 1.28) : le poste repart de zéro tout seul, l'accord tient encore.
        // Pas juste après l'ordre : ses boucles se croisent encore, un second ordre recommencerait tout.
        Assert.AreEqual((false, false), await Connect("jeton-jamais-recu"));
        Time.Adjust(TimeSpan.FromSeconds(11));
        Assert.AreEqual((false, true), await Connect("jeton-jamais-recu"));
        dto.ID = Guid.NewGuid().ToString();
        Assert.AreEqual((true, false), await Connect(null, "jeton-recu"));

        // Accord fini une fois ce jeton prouvé.
        Assert.AreEqual((true, false), await Connect("jeton-recu"));
        dto.ID = Guid.NewGuid().ToString();
        Assert.AreEqual((false, false), await Connect(null));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_JetonDifferent_RecuperableAvecAccord()
    {
        var dto = _testData.Org1Device1.ToDto();
        dto.Drives = [];
        await _dataService.AddOrUpdateDevice(dto);
        _dataService.SetServerVerificationToken(dto.ID, "jeton-du-serveur");
        dto.ServerVerificationToken = "preuve-d-un-autre-jeton";

        Assert.IsFalse(await CreateHub(new AgentHubSessionCache(), out var caller).DeviceCameOnline(dto));
        caller.Verify(x => x.DeviceIdConflict(), Times.Never);
        Assert.IsTrue(_refusedAgents.Authorize(dto.ID, _testData.Org1Id));

        Assert.IsFalse(await CreateHub(new AgentHubSessionCache(), out caller).DeviceCameOnline(dto));
        caller.Verify(x => x.DeviceIdConflict(), Times.Once);
        // La fiche et le jeton du vrai poste ne bougent pas.
        Assert.AreEqual("jeton-du-serveur", (await _dataService.GetDevice(dto.ID)).Value?.ServerVerificationToken);
    }

    // L11 : l'agent n'accepte la désinstallation que d'un serveur vérifié. Poste banni qui a prouvé
    // son jeton : le serveur lui prouve le sien, l'agent peut obéir.
    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_Banni_AvecPreuve_ServeurSeProuve()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "jeton-du-poste");
        var settings = await _dataService.GetSettings();
        settings.BannedDevices = [device.ID];
        await _dataService.SaveSettings(settings);

        var hub = CreateHub(new AgentHubSessionCache(), out var caller);
        var dto = device.ToDto();
        dto.ServerVerificationToken = AgentTokenProof.FromAgent("jeton-du-poste", hub.GetAgentChallenge());

        Assert.IsFalse(await hub.DeviceCameOnline(dto));
        caller.Verify(x => x.UninstallAgent(), Times.Once);
        Assert.AreEqual(AgentTokenProof.FromServer("jeton-du-poste", "defi-agent"), hub.ProveServer("defi-agent"));
    }

    // Sans preuve du poste, pas de réponse : ProveServer ne sert pas d'oracle à qui annonce l'ID d'un poste banni.
    [TestMethod]
    [DoNotParallelize]
    public async Task DeviceCameOnline_Banni_SansPreuve_ServeurNeSeProuvePas()
    {
        var device = _testData.Org1Device1;
        device.Drives = [];
        await _dataService.AddOrUpdateDevice(device.ToDto());
        _dataService.SetServerVerificationToken(device.ID, "jeton-du-poste");
        var settings = await _dataService.GetSettings();
        settings.BannedDevices = [device.ID];
        await _dataService.SaveSettings(settings);

        var hub = CreateHub(new AgentHubSessionCache(), out var caller);
        hub.GetAgentChallenge();
        var dto = device.ToDto();
        dto.ServerVerificationToken = "preuve-fausse";

        Assert.IsFalse(await hub.DeviceCameOnline(dto));
        caller.Verify(x => x.UninstallAgent(), Times.Once);
        Assert.AreEqual(string.Empty, hub.ProveServer("defi-agent"));
    }

    private async Task SetAgentVersion(string deviceId, string agentVersion)
    {
        var dto = (await _dataService.GetDevice(deviceId)).Value!.ToDto();
        dto.AgentVersion = agentVersion;
        dto.Drives ??= [];
        await _dataService.AddOrUpdateDevice(dto);
    }

    private AgentHub CreateHub(AgentHubSessionCache sessionCache, out Mock<IAgentHubClient> caller)
    {
        var hub = new AgentHub(
            _dataService,
            sessionCache,
            new Mock<IHubContext<ViewerHub>>().Object,
            Mock.Of<ICircuitManager>(x => x.Connections == Array.Empty<ICircuitConnection>()),
            new Mock<IExpiringTokenService>().Object,
            new Mock<IRemoteControlSessionCache>().Object,
            new Mock<IMessenger>().Object,
            _refusedAgents,
            new Mock<ILogger<AgentHub>>().Object);

        var context = new Mock<HubCallerContext>();
        context.Setup(x => x.ConnectionId).Returns(Guid.NewGuid().ToString());
        context.Setup(x => x.Features).Returns(new FeatureCollection());
        context.Setup(x => x.Items).Returns(new Dictionary<object, object?>());
        hub.Context = context.Object;
        var hubClients = new Mock<IHubCallerClients<IAgentHubClient>>();
        caller = new Mock<IAgentHubClient>();
        hubClients.Setup(x => x.Caller).Returns(caller.Object);
        hub.Clients = hubClients.Object;
        return hub;
    }

    [TestMethod]
    public void SessionCache_DeconnexionAncienne_GardeLaConnexionRecente()
    {
        var sessionCache = new AgentHubSessionCache();
        var device = _testData.Org1Device1;
        sessionCache.AddOrUpdateByConnectionId("ancienne", device);
        sessionCache.AddOrUpdateByConnectionId("recente", device);

        Assert.IsTrue(sessionCache.TryRemoveByConnectionId("ancienne", out _));

        Assert.IsTrue(sessionCache.TryGetConnectionId(device.ID, out var connectionId));
        Assert.AreEqual("recente", connectionId);
    }

    [TestCleanup]
    public void TestCleanup()
    {
        _testData.ClearData();
    }

    [TestInitialize]
    public async Task TestInit()
    {
        _testData = new TestData();
        await _testData.Init();
        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
    }
}
