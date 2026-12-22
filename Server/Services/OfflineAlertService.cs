using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Shared.Entities;
using Remotely.Shared.Services;
using System.Text.Encodings.Web;

namespace Remotely.Server.Services;

/// <summary>
/// Alertes d'état : prévient quand un poste coché « Alerter si hors ligne » ne donne plus signe de vie
/// depuis <see cref="OfflineDelay"/>, puis quand il revient. Panneau d'alertes, et e-mail si
/// l'organisation a renseigné une adresse.
/// </summary>
public class OfflineAlertService : BackgroundService
{
    // Assez long pour un redémarrage avec mises à jour de Windows.
    public static readonly TimeSpan OfflineDelay = TimeSpan.FromMinutes(15);

    private readonly IAppDbFactory _dbFactory;
    private readonly ILogger<OfflineAlertService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DateTimeOffset _startedAt;
    private readonly ISystemTime _systemTime;

    public OfflineAlertService(
        IAppDbFactory dbFactory,
        IServiceScopeFactory scopeFactory,
        ISystemTime systemTime,
        ILogger<OfflineAlertService> logger)
    {
        _dbFactory = dbFactory;
        _scopeFactory = scopeFactory;
        _systemTime = systemTime;
        _logger = logger;
        _startedAt = systemTime.Now;
    }

    public async Task CheckDevices()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        using var dbContext = _dbFactory.GetContext();

        var devices = await dbContext.Devices
            .Where(x => x.AlertWhenOffline || x.OfflineAlertedAt != null)
            .ToArrayAsync();

        var changes = new List<(Device Device, string Message)>();

        foreach (var device in devices)
        {
            var message = GetAlert(device);
            if (!dbContext.ChangeTracker.HasChanges())
            {
                continue;
            }

            if (message is not null)
            {
                await dataService.AddAlert(device.ID, device.OrganizationID, message);
                changes.Add((device, message));
            }
            await dbContext.SaveChangesAsync();
        }

        if (changes.Count == 0)
        {
            return;
        }

        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSenderEx>();

        // Un seul e-mail par organisation et par passage : une coupure peut toucher tout un site.
        foreach (var group in changes.GroupBy(x => x.Device.OrganizationID))
        {
            var email = (await dbContext.Organizations.FindAsync(group.Key))?.AlertEmail;
            if (string.IsNullOrWhiteSpace(email))
            {
                continue;
            }

            var offlineCount = group.Count(x => !x.Device.IsOnline);
            // Nom et alias viennent du poste ou d'un technicien : encodés.
            var lines = group.Select(x =>
                $"<li><strong>{HtmlEncoder.Default.Encode(GetName(x.Device))}</strong> : {HtmlEncoder.Default.Encode(x.Message)}</li>");

            // Échec d'envoi : déjà journalisé par EmailSenderEx, l'alerte reste dans le panneau.
            await emailSender.SendEmailAsync(
                email,
                $"Amarre : {offlineCount} hors ligne, {group.Count() - offlineCount} de retour",
                $"<ul>{string.Concat(lines)}</ul>",
                group.Key);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckDevices();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while checking offline devices.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Application is shutting down.  Stopping offline alert service.");
        }
    }

    private static string GetName(Device device) =>
        string.IsNullOrWhiteSpace(device.Alias) ? $"{device.DeviceName}" : $"{device.Alias} ({device.DeviceName})";

    /// <summary>Met à jour <see cref="Device.OfflineAlertedAt"/> et renvoie l'alerte à envoyer, s'il y en a une.</summary>
    private string? GetAlert(Device device)
    {
        if (!device.AlertWhenOffline)
        {
            device.OfflineAlertedAt = null;
            return null;
        }

        if (device.IsOnline)
        {
            if (device.OfflineAlertedAt is not { } alertedAt)
            {
                return null;
            }

            device.OfflineAlertedAt = null;
            return $"De nouveau en ligne (signalé hors ligne le {alertedAt:dd/MM/yyyy HH:mm}).";
        }

        // Au démarrage du serveur, tous les postes sont hors ligne : leur laisser le temps de revenir.
        var offlineSince = device.LastOnline > _startedAt ? device.LastOnline : _startedAt;
        if (device.OfflineAlertedAt is not null || _systemTime.Now - offlineSince < OfflineDelay)
        {
            return null;
        }

        device.OfflineAlertedAt = _systemTime.Now;
        return $"Hors ligne, dernier contact le {device.LastOnline:dd/MM/yyyy HH:mm}.";
    }
}