using System.Security.Claims;

namespace KwaWicks.Api.Extensions;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Returns the hub_id (branch id) claim when the caller is a branch user, otherwise null.
    /// Used to route the request to the branch's own DynamoDB table.
    /// </summary>
    public static string? GetHubId(this ClaimsPrincipal user)
        => user.FindFirstValue("hub_id");
}
