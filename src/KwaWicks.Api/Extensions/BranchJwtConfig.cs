namespace KwaWicks.Api.Extensions;

public static class BranchJwtConfig
{
    // Returns null when the secret is missing or too short for HS256, which disables branch login.
    public static string? GetSecret(IConfiguration config)
    {
        var secret = config["BranchJwt:Secret"];
        return string.IsNullOrWhiteSpace(secret) || secret.Length < 32 ? null : secret;
    }
}
