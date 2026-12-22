using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.API;
using Remotely.Server.Hubs;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Interfaces;
using System;
using System.Text;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class CorrectifsServeurTests
{
    private TestData _testData = null!;
    private IDataService _dataService = null!;

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
    }

    [TestCleanup]
    public void Cleanup() => _testData.ClearData();

    [TestMethod]
    [DoNotParallelize]
    [DataRow(-1.0)]
    [DataRow(90.0)]
    public async Task FichierPartage_EnvoiSuivant_NeSupprimePasLePrecedent(double retentionInDays)
    {
        var settings = await _dataService.GetSettings();
        settings.DataRetentionInDays = retentionInDays;
        await _dataService.SaveSettings(settings);

        var first = await _dataService.AddSharedFile("a.txt", [1], "text/plain", _testData.Org1Id);
        await _dataService.AddSharedFile("b.txt", [1], "text/plain", _testData.Org1Id);

        Assert.IsTrue((await _dataService.GetSharedFiled(first)).IsSuccess);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task ResetBranding_RemetLesValeursParDefaut()
    {
        await _dataService.UpdateBrandingInfo(_testData.Org1Id, "Perso", [1]);

        await _dataService.ResetBranding(_testData.Org1Id);

        var branding = (await _dataService.GetBrandingInfo(_testData.Org1Id)).Value!;
        Assert.AreEqual(BrandingInfo.Default.Product, branding.Product);
        Assert.IsEmpty(branding.Icon);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DownloadResults_RenvoieLeResultatDeSonOrganisation()
    {
        var saved = await _dataService.AddScriptResult(new ScriptResultDto
        {
            DeviceID = _testData.Org1Device1.ID,
            ScriptInput = "hostname",
            StandardOutput = ["sortie-du-poste"],
        });

        var file = await CreateController(_testData.Org1Id).DownloadResults(saved.Value!.ID) as FileContentResult;
        Assert.Contains("sortie-du-poste", Encoding.UTF8.GetString(file!.FileContents));

        Assert.IsInstanceOfType<NotFoundResult>(await CreateController(_testData.Org2Id).DownloadResults(saved.Value.ID));
        Assert.IsInstanceOfType<NotFoundResult>(await CreateController(_testData.Org1Id).DownloadResults("inconnu"));

        ScriptResultsController CreateController(string organizationId)
        {
            var controller = new ScriptResultsController(
                _dataService, Mock.Of<IEmailSenderEx>(), NullLogger<ScriptResultsController>.Instance)
            {
                ControllerContext = new() { HttpContext = new DefaultHttpContext() }
            };
            controller.Request.Headers["OrganizationID"] = organizationId;
            return controller;
        }
    }

    // Une page ouverte garde l'utilisateur lu à l'ouverture : ses droits d'avant ne comptent plus.
    [TestMethod]
    [DoNotParallelize]
    public async Task DroitsSurUnPoste_LusEnBase_PasDansLaPageOuverte()
    {
        var cached = (await _dataService.GetUserById(_testData.Org1Admin2.Id)).Value!;
        var deviceId = _testData.Org1Device1.ID;
        Assert.IsTrue(cached.IsAdministrator);
        Assert.IsTrue(_dataService.DoesUserHaveAccessToDevice(deviceId, cached));
        Assert.IsFalse(_dataService.DoesUserHaveAccessToDevice(_testData.Org2Device1.ID, cached));

        await _dataService.ChangeUserIsAdmin(_testData.Org1Id, cached.Id, false);
        // Un ancien administrateur rejoint le groupe par défaut : l'en retirer aussi.
        var groupId = (await _dataService.GetDevice(deviceId)).Value!.DeviceGroupID;
        await _dataService.RemoveUserFromDeviceGroup(_testData.Org1Id, groupId!, cached.Id);

        Assert.IsTrue(cached.IsAdministrator);
        Assert.IsFalse(_dataService.DoesUserHaveAccessToDevice(deviceId, cached));
        Assert.IsEmpty(_dataService.FilterDeviceIdsByUserPermission([deviceId], cached));
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task PriseEnMainParApi_SuitLesReglagesDAccord(bool enforceConsent, bool notifyUser)
    {
        var settings = await _dataService.GetSettings();
        settings.EnforceAttendedAccess = enforceConsent;
        settings.RemoteControlNotifyUser = notifyUser;
        await _dataService.SaveSettings(settings);

        var device = _testData.Org1Device1;
        string? connectionId = "agent";
        var agentCache = new Mock<IAgentHubSessionCache>();
        agentCache.Setup(x => x.TryGetByDeviceId(device.ID, out device)).Returns(true);
        agentCache.Setup(x => x.TryGetConnectionId(device.ID, out connectionId)).Returns(true);

        RemoteControlSession? created = null;
        var sessions = new Mock<IRemoteControlSessionCache>();
        sessions
            .Setup(x => x.AddOrUpdate(It.IsAny<string>(), It.IsAny<RemoteControlSession>(),
                It.IsAny<Func<string, RemoteControlSession, RemoteControlSession>>()))
            .Callback((string _, RemoteControlSession session, Func<string, RemoteControlSession, RemoteControlSession> _) =>
            {
                created = session;
                session.SetSessionReadyState(true);
            });
        var agentClients = Mock.Of<IHubClients<IAgentHubClient>>(x => x.Client(It.IsAny<string>()) == Mock.Of<IAgentHubClient>());
        var controller = new RemoteControlController(
            _dataService,
            sessions.Object,
            Mock.Of<IHubContext<AgentHub, IAgentHubClient>>(x => x.Clients == agentClients),
            agentCache.Object,
            Mock.Of<IOtpProvider>())
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["OrganizationID"] = _testData.Org1Id;

        Assert.IsInstanceOfType<OkObjectResult>(await controller.Get(device.ID));
        Assert.AreEqual(enforceConsent, created!.RequireConsent);
        Assert.AreEqual(notifyUser, created.NotifyUserOnStart);
    }

    // Europe/Paris : heure d'hiver le 25/10/2026, heure d'été le 28/03/2027 (2 h devient 3 h).
    [TestMethod]
    [DataRow(RepeatInterval.Daily, "2026-10-20T08:00:00+02:00", "2026-10-25T09:00:00+01:00", "2026-10-26T08:00:00+01:00")]
    [DataRow(RepeatInterval.Daily, "2026-10-20T08:00:00+02:00", "2026-10-24T08:00:01+02:00", "2026-10-25T08:00:00+01:00")]
    [DataRow(RepeatInterval.Weekly, "2027-03-22T08:00:00+01:00", "2027-03-22T08:00:05+01:00", "2027-03-29T08:00:00+02:00")]
    [DataRow(RepeatInterval.Monthly, "2026-10-01T08:00:00+02:00", "2026-10-01T08:00:05+02:00", "2026-11-01T08:00:00+01:00")]
    [DataRow(RepeatInterval.Monthly, "2027-01-31T08:00:00+01:00", "2027-02-28T08:00:05+01:00", "2027-03-31T08:00:00+02:00")]
    [DataRow(RepeatInterval.Daily, "2027-03-20T02:30:00+01:00", "2027-03-27T02:30:05+01:00", "2027-03-28T03:30:00+02:00")]
    [DataRow(RepeatInterval.Daily, "2027-03-20T02:30:00+01:00", "2027-03-28T03:30:05+02:00", "2027-03-29T02:30:00+02:00")]
    public void Planification_GardeSonHeureAuChangementDHeure(RepeatInterval interval, string startAt, string now, string expected)
    {
        var schedule = new ScriptSchedule { Name = "essai", Interval = interval, StartAt = DateTimeOffset.Parse(startAt) };

        var next = ScriptScheduleDispatcher.GetNextRun(
            schedule, DateTimeOffset.Parse(now), TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));

        Assert.AreEqual(DateTimeOffset.Parse(expected), next);
        Assert.AreEqual(DateTimeOffset.Parse(expected).Offset, next.Offset);
    }
}
