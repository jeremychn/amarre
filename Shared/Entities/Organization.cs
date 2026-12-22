using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Remotely.Shared.Entities;

public class Organization
{
    // Reçoit les alertes d'état des postes (hors ligne, de retour). Vide : panneau d'alertes seulement.
    public string? AlertEmail { get; set; }

    public ICollection<Alert> Alerts { get; set; } = [];

    public ICollection<ApiToken> ApiTokens { get; set; } = [];

    public BrandingInfo? BrandingInfo { get; set; }
    public string? BrandingInfoId { get; set; }

    public ICollection<ScriptResult> ScriptResults { get; set; } = [];

    public ICollection<ScriptRun> ScriptRuns { get; set; } = [];
    public ICollection<SavedScript> SavedScripts { get; set; } = [];

    public ICollection<ScriptSchedule> ScriptSchedules { get; set; } = [];

    public ICollection<DeviceGroup> DeviceGroups { get; set; } = [];

    public ICollection<Device> Devices { get; set; } = [];

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public string ID { get; set; } = null!;

    public ICollection<InviteLink> InviteLinks { get; set; } = [];

    public bool IsDefaultOrganization { get; set; }

    // Secret d'enrôlement de l'organisation : exigé d'un poste inconnu pour qu'il s'enrôle, quand
    // le réglage RequireEnrollmentSecret est actif. Nul pour les organisations créées avant la migration.
    public string? EnrollmentSecret { get; set; }

    [StringLength(25)]
    public required string OrganizationName { get; set; }

    public ICollection<RemotelyUser> RemotelyUsers { get; set; } = [];
    public ICollection<SharedFile> SharedFiles { get; set; } = [];
}