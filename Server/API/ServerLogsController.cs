using Microsoft.AspNetCore.Mvc;
using Remotely.Server.Auth;
using Remotely.Server.Services;

namespace Remotely.Server.API;

[Route("api/[controller]")]
[ApiController]
public class ServerLogsController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly ILogsManager _logsManager;
    private readonly IAuditLog _auditLog;
    private readonly ILogger<ServerLogsController> _logger;

    public ServerLogsController(
        IDataService dataService,
        ILogsManager logsManager,
        IAuditLog auditLog,
        ILogger<ServerLogsController> logger)
    {
        _dataService = dataService;
        _logsManager = logsManager;
        _auditLog = auditLog;
        _logger = logger;
    }

    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [HttpGet("Download")]
    public async Task<IActionResult> Download()
    {
        if (!await IsServerAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        _logger.LogInformation(
            "Downloading server logs. Remote IP: {ip}",
            HttpContext.Connection.RemoteIpAddress);

        var zipFile = await _logsManager.ZipAllLogs();

        Response.OnCompleted(() =>
        {
            if (zipFile.Directory is null)
            {
                return Task.CompletedTask;
            }

            zipFile.Directory.Delete(true);
            return Task.CompletedTask;
        });

        return File(zipFile.OpenRead(), "application/octet-stream", zipFile.Name);
    }

    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [HttpGet("Audit")]
    public async Task<IActionResult> Audit()
    {
        if (!await IsServerAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return File(_auditLog.Export(), "text/csv", $"Amarre_Audit-{DateTimeOffset.Now:yyyy-MM-dd-HH-mm-ss}.csv");
    }

    // Les journaux couvrent toutes les organisations : administrateurs du serveur uniquement (jamais une clé API).
    private async Task<bool> IsServerAdmin()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var userResult = await _dataService.GetUserByName($"{User.Identity.Name}");
        return userResult.IsSuccess && userResult.Value.IsServerAdmin;
    }
}
