using System.Security.Claims;
using DistroHub.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;

namespace DistroHub.Services;

public class CustomAuthStateProvider : AuthenticationStateProvider
{
    private const string StorageKey = "distrohub_user";
    private readonly ProtectedSessionStorage _storage;
    private static readonly AuthenticationState Anonymous =
        new(new ClaimsPrincipal(new ClaimsIdentity()));

    public SessionUser? CurrentUser { get; private set; }

    public CustomAuthStateProvider(ProtectedSessionStorage storage) => _storage = storage;

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        if (CurrentUser == null)
        {
            try
            {
                var result = await _storage.GetAsync<SessionUser>(StorageKey);
                if (result.Success) CurrentUser = result.Value;
            }
            catch { /* browser not ready yet, treat as logged out */ }
        }
        return CurrentUser == null ? Anonymous : new AuthenticationState(BuildPrincipal(CurrentUser));
    }

    public async Task SignInAsync(SessionUser user)
    {
        CurrentUser = user;
        await _storage.SetAsync(StorageKey, user);
        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(BuildPrincipal(user))));
    }

    public async Task SignOutAsync()
    {
        CurrentUser = null;
        await _storage.DeleteAsync(StorageKey);
        NotifyAuthenticationStateChanged(Task.FromResult(Anonymous));
    }

    private static ClaimsPrincipal BuildPrincipal(SessionUser u) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new Claim(ClaimTypes.Name, u.FullName),
            new Claim(ClaimTypes.Email, u.Email),
            new Claim(ClaimTypes.Role, u.Role),
            new Claim("BusinessName", u.BusinessName ?? "")
        }, "DistroHubAuth"));
}