using Microsoft.AspNetCore.Authorization;
using Remotely.Server.Services;

namespace Remotely.Server.Auth;

/// <summary>Page interdite à un compte limité à l'assistance.</summary>
public class FullAccessRequirement : IAuthorizationRequirement
{
}

public class FullAccessRequirementHandler(IDataService dataService) : AuthorizationHandler<FullAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, FullAccessRequirement requirement)
    {
        var userName = context.User.Identity?.Name;
        if (context.User.Identity?.IsAuthenticated == true &&
            !string.IsNullOrWhiteSpace(userName) &&
            await dataService.GetUserByName(userName) is { IsSuccess: true } user &&
            user.Value.HasFullAccess)
        {
            context.Succeed(requirement);
        }
    }
}