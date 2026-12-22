using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Utilities;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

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
    /// <summary>Accord d'un quart d'heure, qui prend fin dès que le poste a prouvé son nouveau jeton.</summary>
    bool Authorize(string deviceId, string organizationId);
    bool IsAuthorized(string deviceId, string organizationId);
    /// <summary>Le poste doit recevoir l'ordre de prendre un nouvel ID.</summary>
    bool ShouldOrderNewId(DeviceClientDto device);
    /// <summary>Le poste va revenir sous un nouvel ID : l'autorisation suit son matériel.</summary>
    void MoveAuthorizationToHardware(DeviceClientDto device);
    bool CanEnroll(DeviceClientDto device);
    /// <summary>Le poste a prouvé son jeton : l'accord a servi.</summary>
    void EndAuthorization(DeviceClientDto device);
    /// <summary>Poste réenregistré, coupé avant d'avoir prouvé son jeton : l'accord repart pour un quart d'heure.</summary>
    void RenewAuthorization(Device device);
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
    // Juste après l'ordre, l'agent s'annonce parfois encore sous son ancien ID : lui en faire prendre un autre recommencerait tout.
    private static readonly TimeSpan _orderGracePeriod = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, RefusedAgent> _agents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Authorization> _authorizations = new(StringComparer.OrdinalIgnoreCase);

    private record Authorization(DateTimeOffset Until, string OrderedId = "", DateTimeOffset OrderedAt = default);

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
        _authorizations[DeviceKey(deviceId, organizationId)] = new(Time.Now + _authorizationTime);
        return true;
    }

    public bool IsAuthorized(string deviceId, string organizationId) =>
        IsValid(DeviceKey(deviceId, organizationId), out _);

    // Par le matériel aussi : un agent 1.28 perd parfois son nouveau jeton en s'enregistrant (envoi sans réponse, sur une
    // connexion qu'une autre boucle vient de remplacer). Il reçoit alors un nouvel ordre au lieu d'être refusé pour de bon.
    public bool ShouldOrderNewId(DeviceClientDto device) =>
        IsAuthorized(device.ID, device.OrganizationID) ||
        (!string.IsNullOrWhiteSpace(device.HardwareId) &&
            IsValid(HardwareKey(device), out var authorization) &&
            !(authorization.OrderedId == device.ID && Time.Now - authorization.OrderedAt < _orderGracePeriod));

    public void MoveAuthorizationToHardware(DeviceClientDto device)
    {
        _authorizations.TryRemove(DeviceKey(device.ID, device.OrganizationID), out _);
        if (!string.IsNullOrWhiteSpace(device.HardwareId))
        {
            _authorizations[HardwareKey(device)] = new(Time.Now + _authorizationTime, device.ID, Time.Now);
        }
        Remove(device.ID);
    }

    // Par le matériel, seulement sans jeton : le poste revient d'un ordre.
    public bool CanEnroll(DeviceClientDto device) =>
        IsAuthorized(device.ID, device.OrganizationID) ||
        (string.IsNullOrEmpty(device.ServerVerificationToken) &&
            !string.IsNullOrWhiteSpace(device.HardwareId) &&
            IsValid(HardwareKey(device), out _));

    public void EndAuthorization(DeviceClientDto device)
    {
        _authorizations.TryRemove(DeviceKey(device.ID, device.OrganizationID), out _);
        _authorizations.TryRemove(HardwareKey(device), out _);
    }

    public void RenewAuthorization(Device device)
    {
        // Même expiré : la connexion a pu durer des jours. Rien à renouveler si le poste a prouvé son jeton depuis.
        var key = HardwareKey(device.OrganizationID, device.HardwareId, device.DeviceName);
        if (_authorizations.TryGetValue(key, out var authorization))
        {
            _authorizations.TryUpdate(key, authorization with { Until = Time.Now + _authorizationTime }, authorization);
        }
    }

    private bool IsValid(string key, [NotNullWhen(true)] out Authorization? authorization) =>
        _authorizations.TryGetValue(key, out authorization) && authorization.Until > Time.Now;

    private static string DeviceKey(string deviceId, string organizationId) => $"id|{organizationId}|{deviceId}";

    private static string HardwareKey(DeviceClientDto device) =>
        HardwareKey(device.OrganizationID, device.HardwareId, device.DeviceName);

    private static string HardwareKey(string organizationId, string? hardwareId, string? deviceName) =>
        $"hw|{organizationId}|{hardwareId}|{deviceName}";

    private static string Truncate(string? value) => value is { Length: > 100 } ? value[..100] : value ?? string.Empty;
}
