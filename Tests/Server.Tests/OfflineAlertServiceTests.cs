using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Data;
using Remotely.Server.Services;
using Remotely.Shared.Extensions;
using Remotely.Shared.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
[DoNotParallelize]
public class OfflineAlertServiceTests
{
    private readonly List<(string To, string Subject, string Body)> _emails = [];
    private readonly SystemTime _time = new();
    private IDataService _dataService = null!;
    private bool _emailResult = true;
    private OfflineAlertService _service = null!;
    private TestData _testData = null!;

    private string DeviceId => _testData.Org1Device1.ID;

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        _time.Set(DateTimeOffset.Now.AddHours(-1));
        _service = CreateService();
        _time.Set(DateTimeOffset.Now);
    }

    [TestMethod]
    public async Task HorsLigne_UneSeuleAlerteApresLeDelai_PuisRetour()
    {
        await Watch();
        _dataService.DeviceDisconnected(DeviceId);

        _time.Offset(TimeSpan.FromMinutes(14));
        await _service.CheckDevices();
        Assert.HasCount(0, Alerts());

        _time.Offset(TimeSpan.FromMinutes(2));
        await _service.CheckDevices();
        await _service.CheckDevices();
        Assert.HasCount(1, Alerts());
        StringAssert.StartsWith(Alerts()[0], "Hors ligne");

        await _dataService.AddOrUpdateDevice(_testData.Org1Device1.ToDto());
        await _service.CheckDevices();
        await _service.CheckDevices();
        Assert.HasCount(2, Alerts());
        Assert.IsTrue(Alerts().Any(x => x.StartsWith("De nouveau en ligne")));

        // Pas d'adresse sur l'organisation : aucun e-mail.
        Assert.HasCount(0, _emails);
    }

    [TestMethod]
    public async Task CaseNonCochee_AucuneAlerte()
    {
        _dataService.DeviceDisconnected(DeviceId);
        _time.Offset(TimeSpan.FromDays(3));
        await _service.CheckDevices();
        Assert.HasCount(0, Alerts());
    }

    [TestMethod]
    public async Task CaseDecocheePendantAbsence_PasDAlerteDeRetour()
    {
        await Watch();
        _dataService.DeviceDisconnected(DeviceId);
        _time.Offset(TimeSpan.FromMinutes(16));
        await _service.CheckDevices();

        await _dataService.UpdateDevice(DeviceId, "", "", _testData.Org1Group1.ID, "", false);
        await _dataService.AddOrUpdateDevice(_testData.Org1Device1.ToDto());
        await _service.CheckDevices();
        Assert.HasCount(1, Alerts());
    }

    [TestMethod]
    public async Task RedemarrageDuServeur_DelaiCompteDepuisLeDemarrage()
    {
        await Watch();
        _dataService.DeviceDisconnected(DeviceId);
        _time.Offset(TimeSpan.FromHours(5));
        _service = CreateService();

        _time.Offset(TimeSpan.FromMinutes(14));
        await _service.CheckDevices();
        Assert.HasCount(0, Alerts());

        _time.Offset(TimeSpan.FromMinutes(2));
        await _service.CheckDevices();
        Assert.HasCount(1, Alerts());
    }

    [TestMethod]
    public async Task Email_NomEncode_EchecSansPerdreLAlerte()
    {
        await Watch(alias: "<b>Serveur</b>");
        Assert.IsFalse((await _dataService.UpdateAlertEmail(_testData.Org1Id, "pas une adresse@")).IsSuccess);
        Assert.IsTrue((await _dataService.UpdateAlertEmail(_testData.Org1Id, " alertes@exemple.test ")).IsSuccess);
        _emailResult = false;
        _dataService.DeviceDisconnected(DeviceId);
        _time.Offset(TimeSpan.FromMinutes(16));

        await _service.CheckDevices();
        await _service.CheckDevices();

        Assert.HasCount(1, _emails);
        Assert.AreEqual("alertes@exemple.test", _emails[0].To);
        Assert.AreEqual("Amarre : 1 hors ligne, 0 de retour", _emails[0].Subject);
        StringAssert.Contains(_emails[0].Body, "&lt;b&gt;Serveur&lt;/b&gt;");
        Assert.HasCount(1, Alerts());
        // L'autre organisation ne voit rien.
        Assert.IsEmpty(_dataService.GetAlerts(_testData.Org2Admin1.Id));
    }

    // Migration écrite à la main : le modèle ne doit pas s'en écarter (sinon le serveur refuse de démarrer).
    [TestMethod]
    [DataRow("sqlite")]
    [DataRow("postgresql")]
    public void Migrations_CorrespondentAuModele(string provider)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:SQLite"] = "Data Source=:memory:",
            ["ConnectionStrings:PostgreSQL"] = "Host=localhost;Database=x"
        }).Build();
        var env = new Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        env.Setup(x => x.EnvironmentName).Returns(Environments.Production);
        using AppDb db = provider == "sqlite"
            ? new SqliteDbContext(configuration, env.Object)
            : new PostgreSqlDbContext(configuration, env.Object);

        Assert.IsFalse(db.Database.HasPendingModelChanges());
    }

    private string[] Alerts() =>
        _dataService.GetAlerts(_testData.Org1Admin1.Id).Select(x => $"{x.Message}").ToArray();

    private OfflineAlertService CreateService()
    {
        var emailSender = new Mock<IEmailSenderEx>();
        emailSender
            .Setup(x => x.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>()))
            .Callback((string to, string subject, string body, string? _) => _emails.Add((to, subject, body)))
            .ReturnsAsync(() => _emailResult);

        var services = new ServiceCollection()
            .AddSingleton(_dataService)
            .AddSingleton(emailSender.Object)
            .BuildServiceProvider();

        return new OfflineAlertService(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            services.GetRequiredService<IServiceScopeFactory>(),
            _time,
            new Mock<ILogger<OfflineAlertService>>().Object);
    }

    private Task Watch(string alias = "") =>
        _dataService.UpdateDevice(DeviceId, "", alias, _testData.Org1Group1.ID, "", true);
}