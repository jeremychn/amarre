using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Enums;
using Remotely.Server.Hubs;
using Remotely.Server.Models.Messages;
using Remotely.Server.Services;
using Remotely.Server.Services.Stores;
using Remotely.Shared.Attributes;
using Remotely.Shared.Entities;
using Remotely.Shared.Utilities;
using System.Collections;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace Remotely.Server.Components.Devices;

[Authorize]
public partial class DevicesFrame : AuthComponentBase
{
    private readonly List<Device> _allDevices = new();
    private readonly string _deviceGroupAll = Guid.NewGuid().ToString();
    private readonly string _deviceGroupNone = Guid.NewGuid().ToString();
    private readonly List<DeviceGroup> _deviceGroups = new();
    private readonly SemaphoreSlim _devicesLock = new(1,1);
    private readonly List<Device> _filteredDevices = new();
    private readonly List<Device> _prependedDevices = new();
    private readonly List<PropertyInfo> _sortableProperties = new();
    private int _currentPage = 1;
    private int _devicesPerPage = 25;
    private string? _filter;
    private bool _hideOfflineDevices = true;
    private string _lastFilterState = string.Empty;
    private string? _selectedGroupId;
    private string _selectedSortProperty = "DeviceName";
    private ListSortDirection _sortDirection;
    private Version? _currentAgentVersion;
    private QuickFilter _quickFilter;
    private string _bulkGroupId = string.Empty;

    private enum QuickFilter { None, Online, Outdated, Offline, DiskFull, LongUptime, Silent }

    [Inject]
    private ISelectedCardsStore CardStore { get; init; } = null!;

    [Inject]
    private ICircuitConnection CircuitConnection { get; init; } = null!;

    private string CurrentFilterState
    {
        get
        {
            return
                $"{_filter}" +
                $"{_selectedGroupId}|" +
                $"{_selectedSortProperty}|" +
                $"{_sortDirection}|" +
                $"{_hideOfflineDevices}|" +
                $"{_quickFilter}|" +
                $"{_currentPage}|" +
                $"{_devicesPerPage}|";
        }
    }
    [Inject]
    private IDataService DataService { get; init; } = null!;

    private Device[] DisplayedDevices => GetDisplayedDevices();

    [Inject]
    private IJsInterop JsInterop { get; init; } = null!;

    [Inject]
    private ILogger<DevicesFrame> Logger { get; init; } = null!;

    [Inject]
    private ITerminalStore TerminalStore { get; init; } = null!;

    [Inject]
    private IToastService ToastService { get; init; } = null!;

    [Inject]
    private IUpgradeService UpgradeService { get; init; } = null!;

    private int TotalPages => (int)Math.Max(1, Math.Ceiling((decimal)_filteredDevices.Count / _devicesPerPage));

    public async Task Refresh()
    {
        _lastFilterState = string.Empty;
        await LoadDevices();
        await InvokeAsync(StateHasChanged);
    }

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        EnsureUserSet();

        await Register<DisplayNotificationMessage, string>(
            CircuitConnection.ConnectionId,
            HandleDisplayNotificationMessage);

        await Register<DeviceStateChangedMessage, string>(
            CircuitConnection.ConnectionId,
            HandleDeviceStateChangedMessage);

        await Register<ScriptResultMessage, string>(
            CircuitConnection.ConnectionId,
            HandleScriptResultMessage);

        _deviceGroups.Clear();

        _deviceGroups.AddRange(DataService.GetDeviceGroups(UserName));

        _selectedGroupId = _deviceGroupAll;

        var sortableProperties = typeof(Device)
            .GetProperties()
            .Where(x => x.CustomAttributes.Any(x => x.AttributeType == typeof(SortableAttribute)));

        _sortableProperties.AddRange(sortableProperties);

        _currentAgentVersion = UpgradeService.GetCurrentAgentVersion();

        await LoadDevices();
    }

    private async Task AddScriptResult(ScriptResult result)
    {
        var deviceResult = await DataService.GetDevice(result.DeviceID);
        if (!deviceResult.IsSuccess)
        {
            return;
        }

        TerminalStore.AddTerminalLine($"{deviceResult.Value.DeviceName} @ {result.TimeStamp}", "font-weight-bold");

        var stdOut = result.StandardOutput ?? Array.Empty<string>();
        var stdErr = result.ErrorOutput ?? Array.Empty<string>();

        foreach (var line in stdOut)
        {
            TerminalStore.AddTerminalLine(line, "text-info");
        }
        foreach (var line in stdErr)
        {
            TerminalStore.AddTerminalLine(line, "text-danger");
        }
        TerminalStore.InvokeLinesChanged();
    }

    private async Task ClearSelectedCard()
    {
        await Messenger.Send(
            new DeviceCardStateChangedMessage(string.Empty, DeviceCardState.Normal),
            CircuitConnection.ConnectionId);
    }

    private void FilterAndSortDevices()
    {
        _filteredDevices.Clear();
        _prependedDevices.Clear();

        foreach (var device in _allDevices)
        {
            if (CardStore.SelectedDevices.Contains(device.ID))
            {
                _prependedDevices.Add(device);
            }

            // Un compteur cliqué remplace la case « En ligne seulement ».
            var matchesQuickFilter = _quickFilter switch
            {
                QuickFilter.Online => device.IsOnline,
                QuickFilter.Outdated => IsOutdated(device),
                QuickFilter.Offline => !device.IsOnline,
                QuickFilter.DiskFull => IsDiskFull(device),
                QuickFilter.LongUptime => IsLongUptime(device),
                QuickFilter.Silent => DeviceUptime.IsSilent(device, Time.Now),
                _ => device.IsOnline || !_hideOfflineDevices
            };

            if (!matchesQuickFilter)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(_filter) &&
                    device.Alias?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.CurrentUser?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.DeviceName?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.Notes?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.Platform?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.Model?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.SerialNumber?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true &&
                    device.Tags?.Contains(_filter, StringComparison.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            if (_selectedGroupId == _deviceGroupAll ||
                _selectedGroupId == device.DeviceGroupID ||
                (
                    _selectedGroupId == _deviceGroupNone &&
                    string.IsNullOrWhiteSpace(device.DeviceGroupID
                )))
            {
                _filteredDevices.Add(device);
            }
        }

        if (!string.IsNullOrWhiteSpace(_selectedSortProperty))
        {
            var direction = _sortDirection == ListSortDirection.Ascending ? 1 : -1;
            _filteredDevices.Sort((a, b) =>
            {
                if (a.IsOnline != b.IsOnline)
                {
                    return b.IsOnline.CompareTo(a.IsOnline);
                }

                var propInfo = _sortableProperties.Find(x => x.Name == _selectedSortProperty);

                var valueA = propInfo?.GetValue(a);
                var valueB = propInfo?.GetValue(b);

                return Comparer.Default.Compare(valueA, valueB) * direction;
            });
        }
    }

    private Device[] GetDisplayedDevices()
    {
        _devicesLock.Wait();
        try
        {
            if (CurrentFilterState != _lastFilterState)
            {
                _lastFilterState = CurrentFilterState;
                FilterAndSortDevices();
            }

            var skipCount = (_currentPage - 1) * _devicesPerPage;
            var devicesForPage = _filteredDevices
                .Except(_prependedDevices)
                .Skip(skipCount)
                .Take(_devicesPerPage);

            return _prependedDevices.Concat(devicesForPage).ToArray();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error while filtering devices.");
            ToastService.ShowToast2("Échec du filtrage des appareils", ToastType.Error);
            return Array.Empty<Device>();
        }
        finally
        {
            _devicesLock.Release();
        }
    }
    private string CounterClass(QuickFilter filter) => _quickFilter == filter ? "active" : "";

    private static bool IsDiskFull(Device device) => device.UsedStoragePercent >= .75;

    private static bool IsLongUptime(Device device) => DeviceUptime.IsLong(device, Time.Now);

    private bool IsOutdated(Device device) => AgentVersion.IsOutdated(device.AgentVersion, _currentAgentVersion);

    private void ToggleQuickFilter(QuickFilter filter)
    {
        _quickFilter = _quickFilter == filter ? QuickFilter.None : filter;
        _currentPage = 1;
    }

    private string GetDisplayName(PropertyInfo propInfo)
    {
        return propInfo.GetCustomAttribute<DisplayAttribute>()?.Name ?? propInfo.Name;
    }

    private string GetSortIcon()
    {
        return $"oi-sort-{_sortDirection.ToString().ToLower()}";
    }

    private async Task HandleDeviceStateChangedMessage(object subscriber, DeviceStateChangedMessage message)
    {
        await _devicesLock.WaitAsync();

        try
        {
            var device = message.Device;

            var index = _allDevices.FindIndex(x => x.ID == device.ID);
            if (index > -1)
            {
                _allDevices[index] = device;
            }
            else
            {
                // Appareil absent de la liste chargée : ne l'ajouter que si l'utilisateur y a accès.
                if (User is null || !DataService.DoesUserHaveAccessToDevice(device.ID, User))
                {
                    return;
                }
                _allDevices.Add(device);
            }

            // Repasser par le filtre : un poste qui passe en ligne ne doit pas s'ajouter à une recherche qui ne le concerne pas.
            FilterAndSortDevices();

            Debouncer.Debounce(
                   TimeSpan.FromSeconds(2),
                   async () =>
                   {
                       await InvokeAsync(StateHasChanged);
                   });
        }
        finally
        {
            _devicesLock.Release();
        }
    }

    private async Task HandleDisplayNotificationMessage(object subscriber, DisplayNotificationMessage message)
    {
        TerminalStore.AddTerminalLine(message.ConsoleText);
        ToastService.ShowToast(message.ToastText, classString: message.ClassName);
        await InvokeAsync(StateHasChanged);
    }
    private async Task HandleRefreshClicked()
    {
        await Refresh();
        ToastService.ShowToast("Appareils actualisés.");
    }

    private async Task HandleScriptResultMessage(object subscriber, ScriptResultMessage message)
    {
        await AddScriptResult(message.ScriptResult);
    }
    private async Task LoadDevices()
    {
        EnsureUserSet();

        await _devicesLock.WaitAsync();
        try
        {
            _allDevices.Clear();

            var devices = DataService.GetDevicesForUser(UserName)
                .OrderByDescending(x => x.IsOnline)
                .ToList();

            _allDevices.AddRange(devices);
        }
        finally
        {
            _devicesLock.Release();
        }
    }
    private void PageDown()
    {
        if (_currentPage > 1)
        {
            _currentPage--;
        }
    }

    private void PageUp()
    {
        if (_currentPage < TotalPages)
        {
            _currentPage++;
        }
    }

    private void SelectAllCards()
    {
        if (CardStore.SelectedDevices.Any())
        {
            CardStore.Clear();
        }
        else
        {
            foreach (var device in _filteredDevices)
            {
                _ = CardStore.Add(device.ID);
            };
        }

        CardStore.InvokeSelectionsChanged();
    }

    public void NotifySelectionChanged() => StateHasChanged();

    private int SelectedCount => CardStore.SelectedDevices.Count();

    private Device[] GetSelectedDevices()
    {
        var selected = CardStore.SelectedDevices.ToHashSet();
        return _allDevices.Where(x => selected.Contains(x.ID)).ToArray();
    }

    private void ClearSelection()
    {
        CardStore.Clear();
        CardStore.InvokeSelectionsChanged();
    }

    private async Task AfterRemoval(int count, string action)
    {
        ClearSelection();
        await Refresh();
        ToastService.ShowToast2($"{action} : {count} poste(s).", ToastType.Success);
    }

    private async Task WakeSelected()
    {
        var offline = GetSelectedDevices().Where(x => !x.IsOnline).ToArray();
        if (offline.Length == 0)
        {
            ToastService.ShowToast2("Aucun poste coché n'est hors ligne.", ToastType.Warning);
            return;
        }

        var result = await CircuitConnection.WakeDevices(offline);
        if (result.IsSuccess)
        {
            ToastService.ShowToast2($"Commandes de réveil envoyées pour {offline.Length} poste(s).", ToastType.Success);
        }
        else
        {
            ToastService.ShowToast2($"Échec de l'envoi des commandes de réveil. Raison : {result.Reason}", ToastType.Error);
        }
    }

    private async Task UpdateSelected()
    {
        var online = GetSelectedDevices().Where(x => x.IsOnline).Select(x => x.ID).ToArray();
        if (online.Length == 0)
        {
            ToastService.ShowToast2("Aucun poste coché n'est en ligne.", ToastType.Warning);
            return;
        }

        await CircuitConnection.UpdateAgents(online);
        ToastService.ShowToast2($"Demande de mise à jour envoyée à {online.Length} poste(s).", ToastType.Success);
    }

    private async Task MoveSelectedToGroup()
    {
        EnsureUserSet();
        // Relu en base : la page peut être restée ouverte depuis une baisse de droits.
        if (!DataService.HasFullAccess(User.Id))
        {
            ToastService.ShowToast("Action refusée : vos droits se limitent à l'assistance.", classString: "bg-warning");
            return;
        }
        var group = _deviceGroups.Find(x => x.ID == _bulkGroupId);
        if (group is null)
        {
            return;
        }

        // Mêmes contrôles que les actions du hub : droits sur le poste et organisation.
        var deviceIds = DataService.FilterDeviceIdsByUserPermission(CardStore.SelectedDevices.ToArray(), User);
        var moved = 0;
        foreach (var deviceId in deviceIds)
        {
            if ((await DataService.AddDeviceToGroup(deviceId, group.ID)).IsSuccess)
            {
                moved++;
                await CircuitConnection.TriggerHeartbeat(deviceId);
            }
        }

        _bulkGroupId = string.Empty;
        await Refresh();
        ToastService.ShowToast2($"{moved} poste(s) déplacé(s) dans « {group.Name} ».", ToastType.Success);
    }

    private async Task UninstallSelected()
    {
        var ids = CardStore.SelectedDevices.ToArray();
        if (!await JsInterop.Confirm(
            $"Désinstaller l'agent de {ids.Length} poste(s) ? C'est définitif.\n\n" +
            "Un poste hors ligne ne reçoit pas l'ordre : son agent reste installé et ne pourra plus se reconnecter " +
            "(même cas que « Supprimer »)."))
        {
            return;
        }

        await CircuitConnection.UninstallAgents(ids);
        await AfterRemoval(ids.Length, "Désinstallation demandée");
    }

    private async Task RemoveSelected()
    {
        var ids = CardStore.SelectedDevices.ToArray();
        if (!await JsInterop.Confirm(
            $"Supprimer {ids.Length} poste(s) ? La fiche est effacée avec le jeton du poste.\n\n" +
            "Un agent encore installé qui a son jeton (1.19 ou plus) sera refusé : pour le récupérer, page Déploiement, " +
            "« Postes refusés ». Pour retirer un poste, préférer « Désinstaller l'agent » pendant qu'il est en ligne."))
        {
            return;
        }

        await CircuitConnection.RemoveDevices(ids);
        await AfterRemoval(ids.Length, "Suppression");
    }

    private void ToggleSortDirection()
    {
        if (_sortDirection == ListSortDirection.Ascending)
        {
            _sortDirection = ListSortDirection.Descending;
        }
        else
        {
            _sortDirection = ListSortDirection.Ascending;
        }
    }

    private async Task WakeDevices()
    {
        EnsureUserSet();

        var offlineDevices = DataService
           .GetDevicesForUser(UserName)
           .Where(x => !x.IsOnline);

        if (_selectedGroupId == _deviceGroupNone)
        {
            offlineDevices = offlineDevices.Where(x => x.DeviceGroupID is null);
        }

        else if (_selectedGroupId != _deviceGroupAll)
        {
            offlineDevices = offlineDevices.Where(x => x.DeviceGroupID == _selectedGroupId);
        }

        var result = await CircuitConnection.WakeDevices(offlineDevices.ToArray());

        if (result.IsSuccess)
        {
            ToastService.ShowToast2(
                "Commandes de réveil envoyées aux appareils voisins.", 
                ToastType.Success);
        }
        else
        {
            ToastService.ShowToast2(
                $"Échec de l'envoi des commandes de réveil. Raison : {result.Reason}", 
                ToastType.Error);
        }
    }
}
