namespace Infrastructure.Services;

/// <summary>Gets the OAuth2 access token Gmail's API needs, refreshing it when it expires.</summary>
public interface IGmailAuthService
{
    Task<string> GetAccessTokenAsync();
}
