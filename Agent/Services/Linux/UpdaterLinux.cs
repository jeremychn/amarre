using Microsoft.Extensions.Logging;
using Remotely.Agent.Interfaces;
using Remotely.Shared.Helpers;
using Remotely.Shared.Utilities;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Agent.Services.Linux;


public class UpdaterLinux : IUpdater
{
    private readonly bool _isArm64 = RuntimeInformation.OSArchitecture == Architecture.Arm64;
    private readonly SemaphoreSlim _checkForUpdatesLock = new(1, 1);
    private readonly IConfigService _configService;
    private readonly IUpdateDownloader _updateDownloader;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<UpdaterLinux> _logger;
    private readonly SemaphoreSlim _installLatestVersionLock = new(1, 1);
    private readonly System.Timers.Timer _updateTimer = new(TimeSpan.FromHours(6).TotalMilliseconds);
    private DateTimeOffset _lastUpdateFailure;

    public UpdaterLinux(
        IConfigService configService,
        IUpdateDownloader updateDownloader,
        IHttpClientFactory httpClientFactory,
        ILogger<UpdaterLinux> logger)
    {
        _configService = configService;
        _updateDownloader = updateDownloader;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }


    public async Task BeginChecking()
    {
        if (EnvironmentHelper.IsDebug)
        {
            return;
        }

        await CheckForUpdates();
        _updateTimer.Elapsed += UpdateTimer_Elapsed;
        _updateTimer.Start();
    }

    public async Task CheckForUpdates()
    {
        if (!await _checkForUpdatesLock.WaitAsync(0))
        {
            return;
        }

        try
        {
            if (EnvironmentHelper.IsDebug)
            {
                return;
            }

            if (_lastUpdateFailure.AddDays(1) > DateTimeOffset.Now)
            {
                _logger.LogInformation("Skipping update check due to previous failure.  Restart the service to try again, or manually install the update.");
                return;
            }


            var connectionInfo = _configService.GetConnectionInfo();
            var serverUrl = _configService.GetConnectionInfo().Host;

            var fileUrl = _isArm64
                ? serverUrl + $"/Content/Remotely-Linux-arm64.zip"
                : serverUrl + $"/Content/Remotely-Linux.zip";

            using var httpClient = _httpClientFactory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Head, fileUrl);

            if (File.Exists("etag.txt"))
            {
                var lastEtag = await File.ReadAllTextAsync("etag.txt");
                if (!string.IsNullOrWhiteSpace(lastEtag) &&
                   EntityTagHeaderValue.TryParse(lastEtag.Trim(), out var etag))
                {
                    request.Headers.IfNoneMatch.Add(etag);
                }
            }

            using var response = await httpClient.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                _logger.LogInformation("Service Updater: Version is current.");
                return;
            }

            _logger.LogInformation("Service Updater: Update found.");

            if (response.Headers.ETag is { } responseEtag)
            {
                await File.WriteAllTextAsync("etag.txt", responseEtag.ToString());
            }

            await InstallLatestVersion();

        }
        catch (WebException ex) when (ex.Response is HttpWebResponse http && http.StatusCode == HttpStatusCode.NotModified)
        {
            _logger.LogInformation("Service Updater: Version is current.");
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while checking for updates.");
        }
        finally
        {
            _checkForUpdatesLock.Release();
        }
    }

    public async Task InstallLatestVersion()
    {
        string? workDir = null;
        try
        {
            await _installLatestVersionLock.WaitAsync();

            var connectionInfo = _configService.GetConnectionInfo();
            var serverUrl = connectionInfo.Host;

            _logger.LogInformation("Service Updater: Downloading install package.");

            workDir = UpdateWorkDirectory.Create();
            var zipPath = Path.Combine(workDir, "RemotelyUpdate.zip");

            var installerPath = Path.Combine(workDir, "RemotelyUpdate.sh");

            string scriptName;

            if (_isArm64)
            {
                scriptName = "Install-Linux-arm64.sh";
            }
            else if (RuntimeInformation.OSDescription.Contains("Ubuntu", StringComparison.OrdinalIgnoreCase))
            {
                scriptName = "Install-Ubuntu-x64.sh";
            }
            else if (RuntimeInformation.OSDescription.Contains("Manjaro", StringComparison.OrdinalIgnoreCase))
            {
                scriptName = "Install-Manjaro-x64.sh";
            }
            else
            {
                throw new PlatformNotSupportedException();
            }

            // Script brut (celui du manifeste), rempli ici après vérification.
            await _updateDownloader.DownloadFile($"{serverUrl}/Content/{scriptName}", installerPath);

            var agentPlatform = _isArm64 ? "linux-arm64" : "linux";
            await _updateDownloader.DownloadFile(
               $"{serverUrl}/API/AgentUpdate/DownloadPackage/{agentPlatform}",
               zipPath);

            await UpdatePackageCheck.EnsureSigned(_updateDownloader, serverUrl!, workDir, _logger,
                (_isArm64 ? "Remotely-Linux-arm64.zip" : "Remotely-Linux.zip", zipPath), (scriptName, installerPath));

            await File.WriteAllTextAsync(installerPath, UpdateManifest.FillBashInstaller(
                await File.ReadAllTextAsync(installerPath), serverUrl!, connectionInfo.OrganizationID ?? ""));

            _logger.LogInformation("Launching installer to perform update.");

            var startInfo = new ProcessStartInfo("sudo");
            foreach (var arg in new[] { "/bin/bash", installerPath, "--path", zipPath })
            {
                startInfo.ArgumentList.Add(arg);
            }
            Process.Start(startInfo);
        }
        catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
        {
            _logger.LogWarning("Timed out while waiting to download update.");
            _lastUpdateFailure = DateTimeOffset.Now;
            UpdateWorkDirectory.TryDelete(workDir);
            UpdatePackageCheck.ForgetEtag();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while installing latest version.");
            _lastUpdateFailure = DateTimeOffset.Now;
            UpdateWorkDirectory.TryDelete(workDir);
            UpdatePackageCheck.ForgetEtag();
        }
        finally
        {
            _installLatestVersionLock.Release();
        }
    }

    private async void UpdateTimer_Elapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        await CheckForUpdates();
    }

}
