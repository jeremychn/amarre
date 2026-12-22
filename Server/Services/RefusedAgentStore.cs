using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Utilities;
using System.Collections.Concurrent;

namespace Remotely.Server.Services;

public enum AgentRefusal
{
    /// <summary>Poste inconnu, secret d'enrôlement absent ou faux.</summary>
    EnrollmentSecret,
    /// <summary>L'agent n'a pas le jeton que le serveur connaît pour ce poste.</summary>
    WrongToken,
    /// <summary>L'agent a un jeton que le serveur n'a plus (fiche supprimée) : c'est lui qui refuse le serveur.</summary>
    UnknownToken,
}

public record RefusedAgent(
    string DeviceId,
    string DeviceName,
    string OrganizationId,
    string PublicIp,
    string AgentVersion,
    string HardwareId,
    AgentRefusal Reason,
    DateTimeOffset LastSeen);

public interface IRefusedAgentStore
{
    void Record(DeviceClientDto device, AgentRefusal reason);
    void Remove(string deviceId);
    RefusedAgent[] GetAll(string organizationId);
    /// <summary>Un seul réenregistrement, dans le quart d'heure. L'accord vaut jusqu'à ce que le jeton du poste soit enregistré.</summary>
    bool Authorize(string deviceId, string organizationId);
    bool IsAuthorized(string deviceId, string organizationId);
    /// <summary>Le poste va revenir sous un nouvel ID : l'autorisation suit son matériel.</summary>
    void MoveAuthorizationToHardware(DeviceClientDto device);
    bool CanEnroll(DeviceClientDto device);
    /// <summary>Le jeton du poste est enregistré : l'accord a servi.</summary>
    void EndAuthorization(Device device);
}

/// <summary>
/// Agents refusés à la connexion, pour les récupérer depuis la page Déploiement sans passer sur le poste.
/// </summary>
/// <remarks>
/// shortcut: en mémoire, vidé au redémarrage du serveur ; un poste refusé réessaie toutes les minutes et revient dans la liste.
/// </remarks>
public class RefusedAgentStore : IRefusedAgentStore
{
    // N'importe qui peut se faire refuser : la liste est bornée.
    private const int MaxAgents = 500;
    private static readonly TimeSpan _authorizationTime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan _keepTime = TimeSpan.FromDays(7);

    private readonly ConcurrentDictionary<string, RefusedAgent> _agents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _authorizations = new(StringComparer.OrdinalIgnoreCase);

    public void Record(DeviceClientDto device, AgentRefusal reason)
    {
        _agents[Truncate(device.ID)] = new RefusedAgent(
            Truncate(device.ID),
            Truncate(device.DeviceName),
            Truncate(device.OrganizationID),
            Truncate(device.PublicIP),
            Truncate(device.AgentVersion),
            Truncate(device.HardwareId),
            reason,
            Time.Now);

        while (_agents.Count > MaxAgents && _agents.Values.MinBy(x => x.LastSeen) is { } oldest)
        {
            _agents.TryRemove(oldest.DeviceId, out _);
        }
    }

    public void Remove(string deviceId) => _agents.TryRemove(deviceId, out _);

    public RefusedAgent[] GetAll(string organizationId) => _agents.Values
        .Where(x => x.LastSeen > Time.Now - _keepTime &&
            string.Equals(x.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(x => x.LastSeen)
        .ToArray();

    public bool Authorize(string deviceId, string organizationId)
    {
        if (!_agents.TryGetValue(deviceId, out var agent) ||
            !string.Equals(agent.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        _authorizations[DeviceKey(deviceId, organizationId)] = Time.Now + _authorizationTime;
        return true;
    }

    public bool IsAuthorized(string deviceId, string organizationId) =>
        IsValid(DeviceKey(deviceId, organizationId));

    public void MoveAuthorizationToHardware(DeviceClientDto device)
    {
        _authorizations.TryRemove(DeviceKey(device.ID, device.OrganizationID), out _);
        if (!string.IsNullOrWhiteSpace(device.HardwareId))
        {
            _authorizations[HardwareKey(device.OrganizationID, device.HardwareId, device.DeviceName)] = Time.Now + _authorizationTime;
        }
        Remove(device.ID);
    }

    // Par le matériel, seulement sans jeton : l'agent s'annonce parfois encore sous son ancien ID juste après l'ordre,
    // et l'accord doit rester au nouveau.
    public bool CanEnroll(DeviceClientDto device) =>
        IsAuthorized(device.ID, device.OrganizationID) ||
        (string.IsNullOrEmpty(device.ServerVerificationToken) &&
            !string.IsNullOrWhiteSpace(device.HardwareId) &&
            IsValid(HardwareKey(device.OrganizationID, device.HardwareId, device.DeviceName)));

    public void EndAuthorization(Device device)
    {
        _authorizations.TryRemove(DeviceKey(device.ID, device.OrganizationID), out _);
        _authorizations.TryRemove(HardwareKey(device.OrganizationID, device.HardwareId, device.DeviceName), out _);
    }

    private bool IsValid(string key) => _authorizations.TryGetValue(key, out var until) && until > Time.Now;

    private static string DeviceKey(string deviceId, string organizationId) => $"id|{organizationId}|{deviceId}";

    private static string HardwareKey(string organizationId, string? hardwareId, string? deviceName) =>
        $"hw|{organizationId}|{hardwareId}|{deviceName}";

    private static string Truncate(string? value) => value is { Length: > 100 } ? value[..100] : value ?? string.Empty;
}
