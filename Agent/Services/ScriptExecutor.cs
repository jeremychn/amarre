using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Remotely.Shared;
using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Agent.Services;

public interface IScriptExecutor
{
    Task RunCommandFromApi(ScriptingShell shell, string requestID, string command, string senderUsername, string authToken, HubConnection hubConnection);
    Task RunCommandFromTerminal(ScriptingShell shell, string command, string authToken, string senderUsername, string senderConnectionID, ScriptInputType scriptInputType, TimeSpan timeout, HubConnection hubConnection);
    Task RunScript(Guid savedScriptId, int scriptRunId, string initiator, ScriptInputType scriptInputType, string authToken);
}

public class ScriptExecutor : IScriptExecutor
{
    private readonly IConfigService _configService;
    private readonly IScriptingShellFactory _scriptingShellFactory;
    private readonly ILogger<ScriptExecutor> _logger;

    // Exécutions déjà reçues depuis le démarrage de l'agent. Le serveur renvoie toutes les 5 minutes celles qui
    // n'ont pas de résultat, même en cours : on ne les relance pas. Valeur : résultat que le serveur n'a pas pris
    // (coupure, jeton expiré), à renvoyer avec le jeton de la demande suivante ; null sinon.
    private readonly Dictionary<int, ScriptResultDto?> _scriptRuns = [];

    // Un script à la fois, comme quand la connexion au serveur les attendait.
    private readonly SemaphoreSlim _scriptLock = new(1, 1);

    public ScriptExecutor(
        IConfigService configService, 
        IScriptingShellFactory scriptingShellFactory,
        ILogger<ScriptExecutor> logger)
    {
        _configService = configService;
        _scriptingShellFactory = scriptingShellFactory;
        _logger = logger;
    }


    public async Task RunCommandFromApi(ScriptingShell shell,
        string requestID,
        string command,
        string senderUsername,
        string authToken,
        HubConnection hubConnection)
    {
        try
        {

            var result = await ExecuteScriptContent(shell, requestID, command, TimeSpan.FromMinutes(AppConstants.ScriptRunExpirationMinutes));

            result.InputType = ScriptInputType.Api;
            result.SenderUserName = senderUsername;

            var responseResult = await SendResultsToApi(result, authToken);
            if (responseResult is null)
            {
                return;
            }
            await hubConnection.SendAsync("ScriptResultViaApi", responseResult.Id, requestID);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running command from API.");
        }
    }

    public async Task RunCommandFromTerminal(ScriptingShell shell,
                string command,
                string authToken,
                string senderUsername,
                string senderConnectionID,
                ScriptInputType scriptInputType,
                TimeSpan timeout,
                HubConnection hubConnection)
    {
        try
        {
            var result = await ExecuteScriptContent(shell, senderConnectionID, command, timeout);

            result.InputType = scriptInputType;
            result.SenderUserName = senderUsername;

            var responseResult = await SendResultsToApi(result, authToken);
            if (responseResult is null)
            {
                return;
            }
            await hubConnection.SendAsync("ScriptResult", responseResult.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running command from terminal.");
            await hubConnection.SendAsync("DisplayMessage",
                "Erreur pendant l'exécution de la commande. Le détail est dans le journal du poste.",
                "Error executing command.",
                "bg-danger",
                senderConnectionID);
        }
    }

    public async Task RunScript(Guid savedScriptId,
                int scriptRunId,
                string initiator,
                ScriptInputType scriptInputType,
                string expiringToken)
    {
        try
        {
            ScriptResultDto? unsentResult;
            bool alreadyReceived;
            lock (_scriptRuns)
            {
                alreadyReceived = !_scriptRuns.TryAdd(scriptRunId, null);
                unsentResult = _scriptRuns[scriptRunId];
                // Pris en charge par cet appel : un autre ordre ne le renvoie pas en double.
                _scriptRuns[scriptRunId] = null;
            }

            if (unsentResult is not null)
            {
                await SendScriptRunResult(scriptRunId, unsentResult, expiringToken);
                return;
            }

            if (alreadyReceived)
            {
                _logger.LogDebug("Script run {scriptRunId} already received.", scriptRunId);
                return;
            }

            // Téléchargé avant d'attendre son tour : le jeton de lecture ne vaut que 2 minutes.
            var savedScript = await GetSavedScript(savedScriptId, expiringToken);

            if (savedScript is null)
            {
                // Rien n'a été exécuté : le prochain envoi du serveur réessaiera.
                lock (_scriptRuns)
                {
                    _scriptRuns.Remove(scriptRunId);
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(savedScript.Content))
            {
                _logger.LogWarning("Script content is empty.  Aborting script run.");
                return;
            }

            ScriptResultDto result;
            await _scriptLock.WaitAsync();
            try
            {
                _logger.LogInformation(
                    "Script run started.  Script ID: {savedScriptId}. Script Run: {scriptRunId}. Initiator: {initiator}.",
                    savedScriptId,
                    scriptRunId,
                    initiator);

                result = await ExecuteScriptContent(savedScript.Shell,
                    Guid.NewGuid().ToString(),
                    savedScript.Content,
                    TimeSpan.FromMinutes(AppConstants.ScriptRunExpirationMinutes));
            }
            finally
            {
                _scriptLock.Release();
            }

            result.SenderUserName = initiator;
            result.ScriptRunId = scriptRunId;
            result.InputType = scriptInputType;
            result.SavedScriptId = savedScriptId;

            await SendScriptRunResult(scriptRunId, result, expiringToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running script.");
        }
    }

    private async Task<SavedScript?> GetSavedScript(Guid savedScriptId, string expiringToken)
    {
        try
        {
            var url = $"{_configService.GetConnectionInfo().Host}/API/SavedScripts/{savedScriptId}";
            using var hc = new HttpClient();
            hc.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, expiringToken);
            using var response = await hc.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Failed to get saved script.  Status Code: {responseStatusCode}", response.StatusCode);
                return null;
            }

            return await response.Content.ReadFromJsonAsync<SavedScript>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get saved script.");
            return null;
        }
    }

    private async Task SendScriptRunResult(int scriptRunId, ScriptResultDto result, string expiringToken)
    {
        ScriptResultResponse? response = null;
        try
        {
            response = await SendResultsToApi(result, expiringToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send script results.");
        }

        if (response is null)
        {
            lock (_scriptRuns)
            {
                _scriptRuns[scriptRunId] = result;
            }
        }
    }

    private async Task<ScriptResultDto> ExecuteScriptContent(
        ScriptingShell shell,
        string terminalSessionId,
        string command,
        TimeSpan timeout)
    {
        switch (shell)
        {
            case ScriptingShell.PSCore:
                return await _scriptingShellFactory
                    .GetOrCreatePsCoreShell(terminalSessionId)
                    .WriteInput(command, timeout);

            case ScriptingShell.WinPS:
                if (EnvironmentHelper.IsWindows)
                {
                    var instance = await _scriptingShellFactory
                      .GetOrCreateExternalShell(ScriptingShell.WinPS, terminalSessionId);

                    return await instance.WriteInput(command, timeout);
                }
                break;

            case ScriptingShell.CMD:
                if (EnvironmentHelper.IsWindows)
                {
                    var instance = await _scriptingShellFactory
                         .GetOrCreateExternalShell(ScriptingShell.CMD, terminalSessionId);

                    return await instance.WriteInput(command, timeout);
                }
                break;

            case ScriptingShell.Bash:
                {
                    var instance = await _scriptingShellFactory
                        .GetOrCreateExternalShell(ScriptingShell.Bash, terminalSessionId);

                    return await instance.WriteInput(command, timeout);
                }
            default:
                break;
        }
        throw new InvalidOperationException($"Unknown shell type: {shell}");
    }
    private async Task<ScriptResultResponse?> SendResultsToApi(ScriptResultDto result, string expiringToken)
    {
        var targetURL = _configService.GetConnectionInfo().Host + $"/API/ScriptResults";

        using var httpClient = new HttpClient();
        httpClient.DefaultRequestHeaders.Add(AppConstants.ExpiringTokenHeaderName, expiringToken);

        using var response = await httpClient.PostAsJsonAsync(targetURL, result);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Failed to send script results.  Status Code: {responseStatusCode}", response.StatusCode);
            return default;
        }

        var content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<ScriptResultResponse>(content, JsonSerializerHelper.CaseInsensitiveOptions);
    }
}