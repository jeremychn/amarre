using Remotely.Server.Enums;
using Remotely.Server.Filters;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Microsoft.AspNetCore.SignalR;

namespace Remotely.Server.Hubs;

public class ViewerHub : Hub<IViewerHubClient>
{
    // ID de session assistée (9 chiffres) ou clé fausse : 10 échecs par compte (ou IP) et par
    // quart d'heure, sinon un compte de n'importe quelle organisation balaie les sessions ouvertes.
    private static readonly AttemptLimiter _sessionLookupFailures = new(10, TimeSpan.FromMinutes(15));

    private readonly IHubContext<DesktopHub, IDesktopHubClient> _desktopHub;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly IDataService _dataService;
    private readonly ISessionRecordingSink _sessionRecordingSink;
    private readonly IRemoteControlSessionCache _desktopSessionCache;
    private readonly ILogger<ViewerHub> _logger;
    private readonly IDesktopStreamCache _streamCache;
    private readonly IOtpProvider _otpProvider;
    private readonly IAuditLog _auditLog;

    public ViewerHub(
        IRemoteControlSessionCache desktopSessionCache,
        IDesktopStreamCache streamCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IHubContext<DesktopHub, IDesktopHubClient> desktopHub,
        ISessionRecordingSink sessionRecordingSink,
        IDataService dataService,
        IOtpProvider otpProvider,
        IAuditLog auditLog,
        ILogger<ViewerHub> logger)
    {
        _desktopSessionCache = desktopSessionCache;
        _streamCache = streamCache;
        _desktopHub = desktopHub;
        _agentHub = agentHub;
        _dataService = dataService;
        _sessionRecordingSink = sessionRecordingSink;
        _otpProvider = otpProvider;
        _auditLog = auditLog;
        _logger = logger;
    }

    private string RequesterDisplayName
    {
        get
        {
            if (Context.Items.TryGetValue(nameof(RequesterDisplayName), out var result) &&
                result is string requesterName)
            {
                return requesterName;
            }
            return string.Empty;
        }
        set
        {
            Context.Items[nameof(RequesterDisplayName)] = value;
        }
    }

    private RemoteControlSession SessionInfo
    {
        get
        {
            if (Context.Items.TryGetValue(nameof(SessionInfo), out var result) &&
                result is RemoteControlSession session)
            {
                return session;
            }

            var newSession = new RemoteControlSession();
            Context.Items[nameof(SessionInfo)] = newSession;
            return newSession;
        }
        set
        {
            Context.Items[nameof(SessionInfo)] = value;
        }
    }
    public async Task<Result> ChangeWindowsSession(int targetWindowsSession)
    {
        try
        {
            if (SessionInfo.Mode != RemoteControlMode.Unattended)
            {
                return Result.Fail("Disponible uniquement en mode sans surveillance.");
            }

            SessionInfo.ViewerList.Remove(Context.ConnectionId);
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .ViewerDisconnected(Context.ConnectionId);

            SessionInfo = SessionInfo.CreateNew();
            _desktopSessionCache.AddOrUpdate($"{SessionInfo.UnattendedSessionId}", SessionInfo);

            await _agentHub.Clients
                .Client(SessionInfo.AgentConnectionId)
                .ChangeWindowsSession(
                    Context.ConnectionId,
                    $"{SessionInfo.UnattendedSessionId}",
                    SessionInfo.AccessKey,
                    SessionInfo.UserConnectionId,
                    SessionInfo.RequesterUserName,
                    SessionInfo.OrganizationName,
                    SessionInfo.OrganizationId,
                    targetWindowsSession);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while changing Windows session.");
            return Result.Fail("Erreur lors du changement de session Windows.");
        }
    }

    public async IAsyncEnumerable<byte[]> GetDesktopStream()
    {
        var sessionResult = await _streamCache.WaitForStreamSession(
            SessionInfo.StreamId,
            Context.ConnectionId,
            TimeSpan.FromSeconds(30));

        if (!sessionResult.IsSuccess)
        {
            _logger.LogError("Timed out while waiting for desktop stream.");
            await Clients.Caller.ShowMessage("Délai de la demande dépassé");
            yield break;
        }

        var signaler = sessionResult.Value;

        if (signaler.Stream is null)
        {
            _logger.LogError("Stream was null.");
            yield break;
        }

        SessionInfo.StreamerState = StreamerState.Connected;

        var chunks = signaler.Stream.GetAsyncEnumerator();
        try
        {
            while (true)
            {
                // Viewer ou poste qui ferme la connexion : fin normale du flux, pas une erreur.
                try
                {
                    if (!await chunks.MoveNextAsync())
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                yield return chunks.Current;
            }
        }
        finally
        {
            await chunks.DisposeAsync();
            signaler.EndSignal.Release();
            _logger.LogInformation("Streaming session ended for {sessionId}.", SessionInfo.StreamId);
        }
    }

    public async Task<RemoteControlViewerOptions> GetViewerOptions()
    {
        var settings = await _dataService.GetSettings();
        return new RemoteControlViewerOptions()
        {
            ShouldRecordSession = settings.EnableRemoteControlRecording
        };
    }

    public async Task InvokeCtrlAltDel()
    {
        try
        {
            await _agentHub.Clients.Client(SessionInfo.AgentConnectionId).InvokeCtrlAltDel();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while invoking Ctrl+Alt+Del.");
        }
    }

    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        if (httpContext is null ||
            !await ViewerAccess.IsAuthorized(_dataService, _otpProvider, httpContext))
        {
            _logger.LogWarning(
                "Viewer hub connection refused (authentication required). IP: {ip}",
                httpContext?.Connection.RemoteIpAddress);
            throw new HubException("Échec d'autorisation.");
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (!string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId))
        {
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .ViewerDisconnected(Context.ConnectionId);
        }

        if (SessionInfo.ViewerList.Remove(Context.ConnectionId))
        {
            Audit("Prise en main terminée");
        }
        await base.OnDisconnectedAsync(exception);
    }

    public Task SendDtoToClient(byte[] dtoWrapper)
    {
        if (string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId))
        {
            return Task.CompletedTask;
        }

        return _desktopHub.Clients
            .Client(SessionInfo.DesktopConnectionId)
            .SendDtoToClient(dtoWrapper, Context.ConnectionId);
    }
    public async Task<Result> SendScreenCastRequestToDevice(string sessionId, string accessKey, string requesterName)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Result.Fail("L'ID de session est vide.");
        }

        var limiterKey = Context.UserIdentifier ?? $"ip:{Context.GetHttpContext()?.Connection.RemoteIpAddress}";
        if (_sessionLookupFailures.IsBlocked(limiterKey))
        {
            _logger.LogWarning("Too many failed session lookups.  Key: {key}.", limiterKey);
            return Result.Fail("Trop d'essais : réessayez dans quelques minutes.");
        }

        if (!_desktopSessionCache.TryGetValue(sessionId, out var session))
        {
            _sessionLookupFailures.TryRecord(limiterKey);
            return Result.Fail("ID de session introuvable.");
        }

        if (session.Mode == RemoteControlMode.Unattended &&
            !DesktopHub.AccessKeyMatches(session.AccessKey, accessKey))
        {
            _sessionLookupFailures.TryRecord(limiterKey);
            _logger.LogError("Access key does not match for unattended session.  " +
                "Session ID: {sessionId}.  " +
                "Requester Name: {requesterName}.  " +
                "Requester Connection ID: {connectionId}",
                sessionId,
                requesterName,
                Context.ConnectionId);
            return Result.Fail("Échec d'autorisation.");
        }

        SessionInfo = session;
        SessionInfo.ViewerList.Add(Context.ConnectionId);
        SessionInfo.StreamId = Guid.NewGuid();
        RequesterDisplayName = requesterName;

        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            SessionInfo.RequesterUserName = Context.User.Identity.Name ?? string.Empty;
            // Le nom saisi est libre : le compte réel l'accompagne dans la demande d'accès.
            if (!string.IsNullOrEmpty(Context.User.Identity.Name) &&
                !string.Equals(requesterName, Context.User.Identity.Name, StringComparison.OrdinalIgnoreCase))
            {
                RequesterDisplayName = string.IsNullOrWhiteSpace(requesterName)
                    ? Context.User.Identity.Name
                    : $"{requesterName} ({Context.User.Identity.Name})";
            }
        }

        var logMessage = $"Remote control session requested.  " +
                            $"Login ID (if logged in): {Context.User?.Identity?.Name}.  " +
                            $"Machine Name: {SessionInfo.MachineName}.  " +
                            $"Stream ID: {SessionInfo.StreamId}.  " +
                            $"Requester Name (if specified): {RequesterDisplayName}.  " +
                            $"Connection ID: {Context.ConnectionId}. User ID: {Context.UserIdentifier}.  " +
                            $"Screen Caster Connection ID: {SessionInfo.DesktopConnectionId}.  " +
                            $"Mode: {SessionInfo.Mode}.  " +
                            $"Requester IP Address: {Context.GetHttpContext()?.Connection?.RemoteIpAddress}";

        _logger.LogInformation("{msg}", logMessage);

        Audit("Prise en main demandée", SessionInfo.Mode == RemoteControlMode.Unattended
            ? SessionInfo.RequireConsent ? "sans surveillance, accord exigé" : "sans surveillance"
            : "client d'assistance, accord exigé");

        if (SessionInfo.Mode == RemoteControlMode.Unattended)
        {
            if (SessionInfo.RequireConsent)
            {
                var request = new RemoteControlAccessRequest(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.OrganizationName);

                var result = await _desktopHub.Clients
                    .Client(SessionInfo.DesktopConnectionId)
                    .PromptForAccess(request);

                if (result != Shared.Enums.PromptForAccessResult.Accepted)
                {
                    Audit("Prise en main refusée", $"{result}");
                    return Result.Fail($"Demande d'accès refusée. Raison : {result}");
                }
            }

            SessionInfo.RequireConsent = false;

            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .GetScreenCast(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.NotifyUserOnStart,
                    SessionInfo.StreamId);
        }
        else
        {
            SessionInfo.Mode = RemoteControlMode.Attended;
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .RequestScreenCast(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.NotifyUserOnStart,
                    SessionInfo.StreamId);
        }

        return Result.Ok();
    }

    public async Task StoreSessionRecording(IAsyncEnumerable<byte[]> webmStream)
    {
        // Enregistrement seulement s'il est activé, pour un lecteur qui a rejoint une session,
        // et un seul à la fois par connexion.
        var settings = await _dataService.GetSettings();
        if (!settings.EnableRemoteControlRecording ||
            !SessionInfo.ViewerList.Contains(Context.ConnectionId) ||
            !Context.Items.TryAdd(RecordingKey, true))
        {
            _logger.LogWarning("Enregistrement de session refusé pour la connexion {connectionId}.", Context.ConnectionId);
            return;
        }

        try
        {
            await _sessionRecordingSink.SinkWebmStream(webmStream, SessionInfo);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Session recording stopped for stream {streamId}.", SessionInfo.StreamId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while storing session recording for stream {streamId}.", SessionInfo.StreamId);
        }
        finally
        {
            Context.Items.Remove(RecordingKey);
        }
    }

    private const string RecordingKey = "SessionRecording";

    private void Audit(string action, string? details = null) =>
        _auditLog.Write(
            SessionInfo.OrganizationId,
            // Sans compte, le nom est celui saisi dans la page : le dire.
            Context.User?.Identity?.Name ?? $"(non connecté) {RequesterDisplayName}",
            action,
            SessionInfo.DeviceId,
            SessionInfo.MachineName,
            $"{details} IP {Context.GetHttpContext()?.Connection.RemoteIpAddress}".Trim());

}
