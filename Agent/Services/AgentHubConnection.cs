using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Remotely.Agent.Extensions;
using Remotely.Agent.Interfaces;
using Remotely.Shared;
using Remotely.Shared.Dtos;
using Remotely.Shared.Enums;
using Remotely.Shared.Helpers;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Utilities;
using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using Timer = System.Timers.Timer;
using Remotely.Desktop.Native.Windows;

namespace Remotely.Agent.Services;

public interface IAgentHubConnection : IAgentHubClient
{
    bool IsConnected { get; }

    Task Connect();
    Task SendHeartbeat();
}

public class AgentHubConnection : IAgentHubConnection, IDisposable
{
    private readonly IAppLauncher _appLauncher;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly IChatClientService _chatService;
    private readonly IConfigService _configService;
    private readonly IDeviceInformationService _deviceInfoService;
    private readonly IFileLogsManager _fileLogsManager;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<AgentHubConnection> _logger;
    private readonly IScriptExecutor _scriptExecutor;
    private readonly IScriptingShellFactory _scriptingShellFactory;
    private readonly IUninstaller _uninstaller;
    private readonly IUpdater _updater;
    private readonly IWakeOnLanService _wakeOnLanService;
    private ConnectionInfo? _connectionInfo;
    private Timer? _heartbeatTimer;
    private HubConnection? _hubConnection;
    private bool _isServerVerified;
    private int _isConnecting;

    public AgentHubConnection(
        IConfigService configService,
        IUninstaller uninstaller,
        IScriptExecutor scriptExecutor,
        IChatClientService chatService,
        IAppLauncher appLauncher,
        IUpdater updater,
        IDeviceInformationService deviceInfoService,
        IHttpClientFactory httpFactory,
        IWakeOnLanService wakeOnLanService,
        IFileLogsManager fileLogsManager,
        IHostApplicationLifetime appLifetime,
        IScriptingShellFactory scriptingShellFactory,
        ILogger<AgentHubConnection> logger)
    {
        _configService = configService;
        _uninstaller = uninstaller;
        _scriptExecutor = scriptExecutor;
        _appLauncher = appLauncher;
        _chatService = chatService;
        _updater = updater;
        _deviceInfoService = deviceInfoService;
        _httpFactory = httpFactory;
        _wakeOnLanService = wakeOnLanService;
        _logger = logger;
        _fileLogsManager = fileLogsManager;
        _appLifetime = appLifetime;
        _scriptingShellFactory = scriptingShellFactory;
    }

    public bool IsConnected => _hubConnection?.State == HubConnectionState.Connected;

    public async Task ChangeWindowsSession(string viewerConnectionId, string sessionId, string accessKey, string userConnectionId, string requesterName, string orgName, string orgId, int targetSessionId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("Session change attempted before server was verified.");
                return;
            }

            await _appLauncher.RestartScreenCaster(new[] { viewerConnectionId }, sessionId, accessKey, userConnectionId, requesterName, orgName, orgId, _hubConnection, targetSessionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while handling ChangeWindowsSession.");
        }
    }

    // Une seule boucle à la fois : un poste refusé dont la connexion tombe et revient en lancerait une de plus
    // à chaque coupure, et finirait par appeler le serveur toutes les secondes.
    public async Task Connect()
    {
        if (Interlocked.Exchange(ref _isConnecting, 1) == 1)
        {
            return;
        }

        try
        {
            await ConnectUntilRegistered();
        }
        finally
        {
            Volatile.Write(ref _isConnecting, 0);
        }
    }

    private async Task ConnectUntilRegistered()
    {
        using var throttle = new SemaphoreSlim(1, 1);

        for (var i = 1; true; i++)
        {
            try
            {
                var waitSeconds = Math.Min(60, Math.Pow(i, 2));
                // This will allow the first attempt to go through immediately, but
                // subsequent attempts will have an exponential delay.
                _ = await throttle.WaitAsync(TimeSpan.FromSeconds(waitSeconds));

                _logger.LogInformation("Attempting to connect to server.");

                _isServerVerified = false;
                _connectionInfo = _configService.GetConnectionInfo();
                CheckHardwareId(_connectionInfo);

                if (string.IsNullOrWhiteSpace(_connectionInfo.OrganizationID))
                {
                    _logger.LogError("Organization ID is not set.  Please set it in the config file.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(_connectionInfo.Host))
                {
                    _logger.LogError("Host (server URL) is not set.  Please set it in the config file.");
                    continue;
                }

                if (_hubConnection is not null)
                {
                    await _hubConnection.DisposeAsync();
                }

                _hubConnection = new HubConnectionBuilder()
                    .WithUrl(_connectionInfo.Host + "/hubs/service")
                    .WithAutomaticReconnect(new RetryPolicy(_logger))
                    .AddMessagePackProtocol()
                    .Build();

                RegisterMessageHandlers();

                _hubConnection.Reconnected += HubConnection_Reconnected;

                await _hubConnection.StartAsync();

                _logger.LogInformation("Connected to server.");

                var device = await _deviceInfoService.CreateDevice(_connectionInfo.DeviceID, _connectionInfo.OrganizationID);
                device.ServerVerificationToken = await GetAgentProof();
                // Secret d'enrôlement : ne sert qu'à la première connexion d'un poste inconnu. Inoffensif ensuite.
                device.EnrollmentSecret = _connectionInfo.EnrollmentSecret ?? string.Empty;

                var result = await _hubConnection.InvokeAsync<bool>("DeviceCameOnline", device);

                if (!result)
                {
                    // Orgnanization ID wasn't found, or this device is already connected.
                    // The above can be caused by temporary issues on the server.  So we'll do
                    // nothing here and wait for it to get resolved.
                    _logger.LogError("There was an issue registering with the server.  The server might be undergoing maintenance, or the supplied organization ID might be incorrect.");
                    continue;
                }

                if (!await VerifyServer())
                {
                    continue;
                }

                if (await CheckForServerMigration())
                {
                    continue;
                }

                // TODO: Move to background service.
                _heartbeatTimer?.Dispose();
                _heartbeatTimer = new Timer(TimeSpan.FromMinutes(5).TotalMilliseconds);
                _heartbeatTimer.Elapsed += HeartbeatTimer_Elapsed;
                _heartbeatTimer.Start();

                await _hubConnection.SendAsync("CheckForPendingScriptRuns");
                await _hubConnection.SendAsync("CheckForPendingRemoteControlSessions");

                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while connecting to server.");
            }
        }
    }

    public async Task DeleteLogs()
    {
        try
        {
            if (!_isServerVerified)
            {
                _logger.LogWarning("Log deletion attempted before server was verified.");
                return;
            }

            await _fileLogsManager.DeleteLogs(_appLifetime.ApplicationStopping);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while deleting logs.");
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _heartbeatTimer?.Dispose();
    }

    public async Task ExecuteCommand(ScriptingShell shell, string command, string authToken, string senderUsername, string senderConnectionId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning(
                    "Command attempted before server was verified.  Shell: {shell}.  Command: {command}.  Sender: {senderConnectionID}",
                    shell,
                    command,
                    senderConnectionId);
                return;
            }

            await _scriptExecutor.RunCommandFromTerminal(
                    shell,
                    command,
                    authToken,
                    senderUsername,
                    senderConnectionId,
                    ScriptInputType.Terminal,
                    TimeSpan.FromSeconds(30),
                    _hubConnection)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while executing command.");
        }
    }

    public Task ExecuteCommandFromApi(ScriptingShell shell, string authToken, string requestID, string command, string senderUsername)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning(
                    "Command attempted before server was verified.  Shell: {shell}.  Command: {command}.  Sender: {senderUsername}",
                    shell,
                    command.Replace("\r", "").Replace("\n", " "),
                    senderUsername.Replace("\r", "").Replace("\n", " "));
                return Task.CompletedTask;
            }

            // Sans attendre la fin, comme RunScript.
            var hubConnection = _hubConnection;
            _ = Task.Run(() => _scriptExecutor
                .RunCommandFromApi(shell, requestID, command, senderUsername, authToken, hubConnection));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while executing command from API.");
        }
        return Task.CompletedTask;
    }

    public async Task GetLogs(string senderConnectionId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("Log retrieval attempted before server was verified.");
                return;
            }

            if (!await _fileLogsManager.AnyLogsExist(_appLifetime.ApplicationStopping))
            {
                var message = "There are no log entries written.";
                await _hubConnection.InvokeAsync("SendLogs", message, senderConnectionId).ConfigureAwait(false);
                return;
            }

            await foreach (var chunk in _fileLogsManager.ReadAllBytes(_appLifetime.ApplicationStopping))
            {
                var lines = Encoding.UTF8.GetString(chunk);
                await _hubConnection.InvokeAsync("SendLogs", lines, senderConnectionId).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while retrieving logs.");
        }
    }

    public async Task GetPowerShellCompletions(string inputText, int currentIndex, CompletionIntent intent, bool? forward, string senderConnectionId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("PowerShell completions requested before server was verified.");
                return;
            }

            var session = _scriptingShellFactory.GetOrCreatePsCoreShell(senderConnectionId);
            var completion = session.GetCompletions(inputText, currentIndex, forward);
            var completionModel = completion.ToPwshCompletion();
            await _hubConnection
                .InvokeAsync("ReturnPowerShellCompletions", completionModel, intent, senderConnectionId)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while getting PowerShell completions.");
        }
    }

    public Task InvokeCtrlAltDel()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                return Task.CompletedTask;
            }

            if (!_isServerVerified)
            {
                _logger.LogWarning("CtrlAltDel attempted before server was verified.");
                return Task.CompletedTask;
            }

            User32.SendSAS(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while invoking CtrlAltDel.");
        }
        return Task.CompletedTask;
    }

    public async Task ReinstallAgent()
    {
        try
        {
            // Télécharge et lance un installeur : jamais sur ordre d'un serveur non vérifié.
            if (!_isServerVerified)
            {
                _logger.LogWarning("Agent reinstall attempted before server was verified.");
                return;
            }

            await _updater.InstallLatestVersion();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while reinstalling agent.");
        }
    }

    public async Task RemoteControl(Guid sessionId, string accessKey, string userConnectionId, string requesterName, string orgName, string orgId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("Remote control attempted before server was verified.");
                return;
            }
            await _appLauncher.LaunchRemoteControl(-1, $"{sessionId}", accessKey, userConnectionId, requesterName, orgName, orgId, _hubConnection);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while starting remote control.");
        }
    }

    public async Task RestartScreenCaster(string[] viewerIds, string sessionId, string accessKey, string userConnectionId, string requesterName, string orgName, string orgId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("Remote control attempted before server was verified.");
                return;
            }
            await _appLauncher.RestartScreenCaster(
                viewerIds,
                sessionId,
                accessKey,
                userConnectionId,
                requesterName,
                orgName,
                orgId,
                _hubConnection);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while restarting screen caster.");
        }
    }

    public Task RunScript(
        Guid savedScriptId,
        int scriptRunId,
        string initiator,
        ScriptInputType scriptInputType,
        string authToken)
    {
        try
        {
            if (!_isServerVerified)
            {
                _logger.LogWarning(
                    "Script run attempted before server was verified.  Script ID: {savedScriptId}.  Initiator: {initiator}",
                    savedScriptId,
                    initiator);
                return Task.CompletedTask;
            }

            // Sans attendre la fin : SignalR traite les ordres un par un, et un script peut durer 30 minutes.
            _ = Task.Run(() => _scriptExecutor.RunScript(savedScriptId, scriptRunId, initiator, scriptInputType, authToken));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running script.");
        }
        return Task.CompletedTask;
    }

    public async Task SendChatMessage(string senderName, string message, string orgName, string orgId, bool disconnected, string senderConnectionId)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("Chat attempted before server was verified.");
                return;
            }

            await _chatService
                .SendMessage(senderName, message, orgName, orgId, disconnected, senderConnectionId, _hubConnection)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while handling chat message.");
        }
    }

    public async Task SendHeartbeat()
    {
        try
        {
            if (_connectionInfo is null || _hubConnection is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_connectionInfo.OrganizationID))
            {
                _logger.LogError("Organization ID is not set.  Please set it in the config file.");
                return;
            }

            var currentInfo = await _deviceInfoService.CreateDevice(_connectionInfo.DeviceID, _connectionInfo.OrganizationID);
            await _hubConnection
                .SendAsync("DeviceHeartbeat", currentInfo)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while sending heartbeat.");
        }
    }

    public async Task TransferFileFromBrowserToAgent(string transferId, string[] fileIds, string requesterId, string expiringToken)
    {
        try
        {
            EnsureHubConnection();

            if (!_isServerVerified)
            {
                _logger.LogWarning("File upload attempted before server was verified.");
                return;
            }

            _logger.LogInformation("File upload started by {requesterID}.", requesterId);

            // Dossier sous le répertoire d'installation, réservé au compte de l'agent : le dossier
            // temporaire laissait un utilisateur local le créer d'avance (ou un lien) et lire ou
            // remplacer les fichiers envoyés.
            var sharedFilePath = RestrictedDirectory.GetOrCreate(Path.Combine(AppContext.BaseDirectory, "SharedFiles"));

            foreach (var fileID in fileIds)
            {
                var url = $"{_connectionInfo?.Host}/API/FileSharing/{fileID}";
                using var client = _httpFactory.CreateClient();
                client.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, expiringToken);
                using var response = await client.GetAsync(url);

                response.EnsureSuccessStatusCode();

                var disposition = response.Content.Headers.ContentDisposition;
                var filename = PathSanitizer.GetSafeFileName(
                    (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"') ?? Path.GetRandomFileName());

                using var rs = await response.Content.ReadAsStreamAsync();
                using var fs = new FileStream(Path.Combine(sharedFilePath, filename), FileMode.Create);
                rs.CopyTo(fs);
            }
            await _hubConnection.SendAsync("TransferCompleted", transferId, requesterId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while transfering file from browser to agent.");
        }
    }

    public Task TriggerHeartbeat() => SendHeartbeat();

    // Seulement d'un serveur vérifié : un faux serveur ne doit pas pouvoir désinstaller l'agent.
    // Poste banni : le serveur l'envoie avant de refuser la connexion, donc avant la vérification ;
    // l'agent lui demande alors la preuve de son jeton (ProveServer), hors du gestionnaire de message
    // (attendre une réponse du serveur dans un gestionnaire bloquerait la réception).
    public Task UninstallAgent()
    {
        if (_isServerVerified)
        {
            Uninstall();
            return Task.CompletedTask;
        }

        var hubConnection = _hubConnection;
        var connectionInfo = _connectionInfo;
        _ = Task.Run(async () =>
        {
            try
            {
                if (hubConnection is not null &&
                    connectionInfo is not null &&
                    await ServerProvesToken(hubConnection, connectionInfo))
                {
                    Uninstall();
                    return;
                }

                _logger.LogWarning("Désinstallation demandée par un serveur non vérifié : ignorée.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while verifying the server before uninstalling.");
            }
        });
        return Task.CompletedTask;
    }

    private void Uninstall()
    {
        try
        {
            _uninstaller.UninstallAgent();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while uninstalling agent.");
        }
    }

    public async Task WakeDevice(string macAddress)
    {
        try
        {
            _logger.LogInformation(
                    "Received request to wake device with MAC address {macAddress}.",
                    macAddress);
            await _wakeOnLanService.WakeDevice(macAddress);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while waking device.");
        }
    }

    private async Task<bool> CheckForServerMigration()
    {
        if (_connectionInfo is null || _hubConnection is null)
        {
            return false;
        }

        var serverUrl = await _hubConnection.InvokeAsync<string>("GetServerUrl");

        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var serverUri) &&
            Uri.TryCreate(_connectionInfo.Host, UriKind.Absolute, out var savedUri) &&
            serverUri.Host != savedUri.Host)
        {
            _connectionInfo.Host = serverUrl.Trim().TrimEnd('/');
            _connectionInfo.ServerVerificationToken = null;
            _configService.SaveConnectionInfo(_connectionInfo);
            await _hubConnection.DisposeAsync();
            return true;
        }
        return false;
    }

    [MemberNotNull(nameof(_hubConnection))]
    private void EnsureHubConnection()
    {
        if (_hubConnection is null || _hubConnection.State != HubConnectionState.Connected)
        {
            throw new InvalidOperationException("Hub connection is not established.");
        }
    }
    private async void HeartbeatTimer_Elapsed(object? sender, ElapsedEventArgs e)
    {
        await SendHeartbeat();
    }

    private async Task HubConnection_Reconnected(string? arg)
    {
        // Pendant Connect(), c'est sa boucle qui enregistre le poste.
        if (_connectionInfo is null || _hubConnection is null || Volatile.Read(ref _isConnecting) == 1)
        {
            return;
        }

        _logger.LogInformation("Reconnected to server.");
        _isServerVerified = false;

        try
        {
            // Nouvelle connexion côté serveur : s'enregistrer d'abord, la vérification de mise à jour peut être longue.
            var device = await _deviceInfoService.CreateDevice(_connectionInfo.DeviceID, $"{_connectionInfo.OrganizationID}");
            device.ServerVerificationToken = await GetAgentProof();

            if (!await _hubConnection.InvokeAsync<bool>("DeviceCameOnline", device) ||
                !await VerifyServer() ||
                await CheckForServerMigration())
            {
                await Connect();
                return;
            }
        }
        catch (Exception ex)
        {
            // Le serveur a coupé la connexion pendant l'enregistrement (Context.Abort) : SignalR ne reconnecte
            // plus après ça, l'agent resterait hors ligne jusqu'au redémarrage du service.
            _logger.LogError(ex, "Error while registering after reconnection.  Starting over.");
            await Connect();
            return;
        }

        await _updater.CheckForUpdates();
    }

    // Poste cloné avec l'agent déjà installé : l'UUID matériel noté n'est plus celui du poste, on tire un nouvel ID.
    // Rien de noté (agent mis à jour) : on note l'UUID et on garde l'ID.
    private void CheckHardwareId(ConnectionInfo connectionInfo)
    {
        var current = HardwareId.Get();
        if (current.Length == 0 || connectionInfo.HardwareId == current)
        {
            return;
        }

        if (!string.IsNullOrEmpty(connectionInfo.HardwareId))
        {
            var oldId = connectionInfo.DeviceID;
            connectionInfo.DeviceID = Guid.NewGuid().ToString();
            connectionInfo.ServerVerificationToken = null;
            _logger.LogWarning(
                "UUID matériel changé ({OldHardwareId} -> {HardwareId}) : poste cloné, DeviceID {OldId} remplacé par {DeviceId}.",
                connectionInfo.HardwareId, current, oldId, connectionInfo.DeviceID);
        }

        connectionInfo.HardwareId = current;
        _configService.SaveConnectionInfo(connectionInfo);
    }

    // Synchrone exprès : le nouvel ID est enregistré avant que la boucle de Connect() relise la config.
    public Task DeviceIdConflict()
    {
        var connectionInfo = _configService.GetConnectionInfo();
        var oldId = connectionInfo.DeviceID;
        connectionInfo.DeviceID = Guid.NewGuid().ToString();
        // Nouveau poste pour le serveur : le jeton de l'original ne vaut rien ici.
        connectionInfo.ServerVerificationToken = null;
        _configService.SaveConnectionInfo(connectionInfo);
        _logger.LogWarning("DeviceID {OldId} déjà utilisé par un autre poste (clone) : nouvel ID {NewId}.", oldId, connectionInfo.DeviceID);
        return Task.CompletedTask;
    }

    private void RegisterMessageHandlers()
    {
        if (_hubConnection is null)
        {
            throw new InvalidOperationException("Hub connection is null.");
        }

        // TODO: Replace all these parameters with a single DTO per method.
        _hubConnection.On<string, string, string, string, string, string, string, int>(
            nameof(ChangeWindowsSession),
            ChangeWindowsSession);

        _hubConnection.On<string, string, string, string, bool, string>(nameof(SendChatMessage), SendChatMessage);

        _hubConnection.On(nameof(InvokeCtrlAltDel), InvokeCtrlAltDel);

        _hubConnection.On(nameof(DeviceIdConflict), DeviceIdConflict);

        _hubConnection.On(nameof(DeleteLogs), DeleteLogs);

        _hubConnection.On<ScriptingShell, string, string, string, string>(nameof(ExecuteCommand), ExecuteCommand);

        _hubConnection.On<ScriptingShell, string, string, string, string>(nameof(ExecuteCommandFromApi), ExecuteCommandFromApi);

        _hubConnection.On<string>(nameof(GetLogs), GetLogs);

        _hubConnection.On<string, int, CompletionIntent, bool?, string>(nameof(GetPowerShellCompletions), GetPowerShellCompletions);

        _hubConnection.On(nameof(ReinstallAgent), ReinstallAgent);

        _hubConnection.On(nameof(UninstallAgent), UninstallAgent);

        _hubConnection.On<Guid, string, string, string, string, string>(nameof(RemoteControl), RemoteControl);

        _hubConnection.On<string[], string, string, string, string, string, string>(
            nameof(RestartScreenCaster),
            RestartScreenCaster);

        _hubConnection.On<Guid, int, string, ScriptInputType, string>(nameof(RunScript), RunScript);

        _hubConnection.On<string, string[], string, string>(
            nameof(TransferFileFromBrowserToAgent),
            TransferFileFromBrowserToAgent);

        _hubConnection.On(nameof(TriggerHeartbeat), TriggerHeartbeat);

        _hubConnection.On<string>(nameof(WakeDevice), WakeDevice);

        // Explorateur de fichiers : le serveur attend la réponse.
        _hubConnection.On<string, DeviceFileListDto>(nameof(ListDeviceDirectory), ListDeviceDirectory);
        _hubConnection.On<string, string, string>(nameof(SendDeviceFile), SendDeviceFile);
        _hubConnection.On<string[], string, string, string>(nameof(ReceiveFilesToFolder), ReceiveFilesToFolder);
    }

    private const string NotVerified = "Serveur non vérifié par l'agent.";

    public Task<DeviceFileListDto> ListDeviceDirectory(string path)
    {
        if (!_isServerVerified)
        {
            return Task.FromResult(new DeviceFileListDto { Path = path, Error = NotVerified });
        }
        return Task.Run(() => DeviceDirectory.List(path));
    }

    // Fichier du poste envoyé au serveur (jeton à usage unique), qui le propose au navigateur.
    public async Task<string> SendDeviceFile(string path, string expiringToken)
    {
        try
        {
            if (!_isServerVerified)
            {
                return NotVerified;
            }

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return "Fichier introuvable.";
            }
            if (file.Length > AppConstants.MaxUploadFileSize)
            {
                return $"Fichier trop gros ({AppConstants.MaxUploadFileSize / 1000 / 1000} Mo au plus).";
            }

            await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var content = new StreamContent(stream);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            using var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, expiringToken);
            var url = $"{_connectionInfo?.Host}/api/FileSharing/from-device?name={Uri.EscapeDataString(file.Name)}";
            using var response = await client.PostAsync(url, content);
            return response.IsSuccessStatusCode ? string.Empty : $"Envoi refusé par le serveur ({(int)response.StatusCode}).";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending a device file to the server.");
            return ex.Message;
        }
    }

    // Fichiers partagés téléchargés dans un dossier choisi par le technicien (rien n'est écrasé).
    public async Task<string> ReceiveFilesToFolder(string[] fileIds, string folder, string expiringToken)
    {
        try
        {
            if (!_isServerVerified)
            {
                return NotVerified;
            }
            if (!Directory.Exists(folder))
            {
                return "Dossier introuvable.";
            }

            foreach (var fileId in fileIds)
            {
                using var client = _httpFactory.CreateClient();
                client.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, expiringToken);
                using var response = await client.GetAsync($"{_connectionInfo?.Host}/API/FileSharing/{fileId}");
                response.EnsureSuccessStatusCode();

                var disposition = response.Content.Headers.ContentDisposition;
                var fileName = PathSanitizer.GetSafeFileName(
                    (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"') ?? Path.GetRandomFileName());

                await using var rs = await response.Content.ReadAsStreamAsync();
                await using var fs = new FileStream(DeviceDirectory.GetFreePath(folder, fileName), FileMode.CreateNew);
                await rs.CopyToAsync(fs);
            }
            return string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while receiving files into a device folder.");
            return ex.Message;
        }
    }

    private async Task<bool> VerifyServer()
    {
        if (_connectionInfo is null || _hubConnection is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_connectionInfo.ServerVerificationToken))
        {
            // Gardé seulement une fois enregistré par le serveur : un jeton qu'il n'a pas bloque le poste pour de bon.
            var newToken = Guid.NewGuid().ToString();
            await _hubConnection.InvokeAsync("SetServerVerificationToken", newToken).ConfigureAwait(false);
            _connectionInfo.ServerVerificationToken = newToken;
            _configService.SaveConnectionInfo(_connectionInfo);
            _isServerVerified = true;
        }
        else
        {
            if (await ServerProvesToken(_hubConnection, _connectionInfo))
            {
                _isServerVerified = true;
            }
            else
            {
                _logger.LogWarning(
                    "Le serveur ne connaît pas le jeton de ce poste : connexion refusée. " +
                    "Faux serveur, ou appareil supprimé côté serveur (page Déploiement du serveur, « Postes refusés » ; ou ici, effacer ServerVerificationToken dans ConnectionInfo.json et redémarrer le service).");
                return false;
            }
        }

        return true;
    }

    // Le serveur signe un défi tiré par l'agent avec le jeton du poste. Sans jeton (jamais enrôlé) : non.
    private static async Task<bool> ServerProvesToken(HubConnection hubConnection, ConnectionInfo connectionInfo)
    {
        var token = connectionInfo.ServerVerificationToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var agentChallenge = AgentTokenProof.NewChallenge();
        var serverProof = await hubConnection.InvokeAsync<string>("ProveServer", agentChallenge);
        return AgentTokenProof.AreEqual(AgentTokenProof.FromServer(token, agentChallenge), serverProof);
    }

    // Le jeton ne quitte jamais le poste : l'agent signe le défi de cette connexion (rien à envoyer avant l'enrôlement).
    private async Task<string> GetAgentProof()
    {
        if (_connectionInfo is null || _hubConnection is null ||
            string.IsNullOrWhiteSpace(_connectionInfo.ServerVerificationToken))
        {
            return string.Empty;
        }

        var serverChallenge = await _hubConnection.InvokeAsync<string>("GetAgentChallenge");
        return AgentTokenProof.FromAgent(_connectionInfo.ServerVerificationToken, serverChallenge);
    }

    private class RetryPolicy : IRetryPolicy
    {
        private readonly ILogger<AgentHubConnection> _logger;

        public RetryPolicy(ILogger<AgentHubConnection> logger)
        {
            _logger = logger;
        }

        public TimeSpan? NextRetryDelay(RetryContext retryContext)
        {
            if (retryContext.PreviousRetryCount == 0)
            {
                return TimeSpan.FromSeconds(3);
            }

            var waitSeconds = Random.Shared.Next(3, 10);
            _logger.LogDebug("Attempting to reconnect in {seconds} seconds.", waitSeconds);
            return TimeSpan.FromSeconds(waitSeconds);
        }
    }
}
