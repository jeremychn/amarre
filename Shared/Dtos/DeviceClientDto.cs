using Remotely.Shared.Models;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace Remotely.Shared.Dtos;

[DataContract]
public class DeviceClientDto
{
    [DataMember]
    public string AgentVersion { get; set; } = string.Empty;

    /// <summary>UUID matériel (vide pour les agents d'avant le 19/10/2026).</summary>
    [DataMember]
    public string HardwareId { get; set; } = string.Empty;

    /// <summary>Jeton partagé avec le serveur (vide pour les agents d'avant la 1.16).</summary>
    [DataMember]
    public string ServerVerificationToken { get; set; } = string.Empty;

    /// <summary>Secret d'enrôlement de l'organisation, porté par l'installeur. Exigé d'un poste inconnu
    /// quand le serveur a RequireEnrollmentSecret actif. Vide sinon.</summary>
    [DataMember]
    public string EnrollmentSecret { get; set; } = string.Empty;

    [DataMember]
    public double CpuUtilization { get; set; }

    [DataMember]
    public string CurrentUser { get; set; } = string.Empty;

    [DataMember]
    public string DeviceName { get; set; } = string.Empty;

    [DataMember]
    public List<Drive> Drives { get; set; } = new();

    [DataMember]
    public string ID { get; set; } = string.Empty;

    [DataMember]
    public bool Is64Bit { get; set; }

    [DataMember]
    public bool IsOnline { get; set; }

    /// <summary>Dernier démarrage du poste (vide pour les agents d'avant la 1.27).</summary>
    [DataMember]
    public DateTimeOffset? LastBootTime { get; set; }

    [DataMember]
    public string[] MacAddresses { get; set; } = Array.Empty<string>();

    // Inventaire : vides pour les agents d'avant la 1.29.
    [DataMember]
    public string Manufacturer { get; set; } = string.Empty;

    [DataMember]
    public string Model { get; set; } = string.Empty;

    [DataMember]
    public string ProcessorName { get; set; } = string.Empty;

    [DataMember]
    public string SerialNumber { get; set; } = string.Empty;

    [DataMember]
    public string OrganizationID { get; set; } = string.Empty;

    [DataMember]
    public Architecture OSArchitecture { get; set; }

    [DataMember]
    public string OSDescription { get; set; } = string.Empty;

    [DataMember]
    public string Platform { get; set; } = string.Empty;

    [DataMember]
    public int ProcessorCount { get; set; }

    [DataMember]
    public string PublicIP { get; set; } = string.Empty;

    [DataMember]
    public double TotalMemory { get; set; }

    [DataMember]
    public double TotalStorage { get; set; }

    [DataMember]
    public double UsedMemory { get; set; }

    [DataMember]
    public double UsedStorage { get; set; }
}
