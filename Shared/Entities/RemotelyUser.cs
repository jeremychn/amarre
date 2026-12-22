using Microsoft.AspNetCore.Identity;
using Remotely.Shared.Models;
using System.Text.Json.Serialization;

namespace Remotely.Shared.Entities;

public class RemotelyUser : IdentityUser
{
    public ICollection<Alert> Alerts { get; set; } = new List<Alert>();

    /// <summary>Droits limités à l'assistance (prise en main, chat, réveil). Sans effet sur un administrateur.</summary>
    public bool AssistanceOnly { get; set; }

    public List<DeviceGroup> DeviceGroups { get; set; } = new();

    // Pour l'affichage : une action vérifie IDataService.HasFullAccess, relu en base.
    [JsonIgnore]
    public bool HasFullAccess => IsAdministrator || !AssistanceOnly;
    public bool IsAdministrator { get; set; }
    public bool IsServerAdmin { get; set; }

    [JsonIgnore]
    public Organization? Organization { get; set; }

    public string OrganizationID { get; set; } = null!;

    public List<SavedScript> SavedScripts { get; set; } = new();
    public List<ScriptSchedule> ScriptSchedules { get; set; } = new();

    public string? TempPassword { get; set; }

    public RemotelyUserOptions? UserOptions { get; set; }
}
