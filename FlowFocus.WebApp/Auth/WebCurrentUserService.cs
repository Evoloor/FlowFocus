using System.Security.Claims;
using FlowFocus.Core.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace FlowFocus.WebApp.Auth;

/// <summary>
/// Резолвер текущего пользователя для HTTP-запросов и Blazor Server circuits.
/// </summary>
public sealed class WebCurrentUserService(
    IHttpContextAccessor httpContextAccessor,
    AuthenticationStateProvider authenticationStateProvider) : ICurrentUserService
{
    private ClaimsPrincipal? GetPrincipal()
    {
        var httpUser = httpContextAccessor.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true)
        {
            return httpUser;
        }

        var authStateTask = authenticationStateProvider.GetAuthenticationStateAsync();
        if (authStateTask.IsCompletedSuccessfully)
        {
            return authStateTask.Result.User;
        }

        return httpUser;
    }

    public bool IsAuthenticated => GetPrincipal()?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var principal = GetPrincipal();
            if (principal?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            var raw = principal.FindFirstValue(FlowFocusClaimTypes.UserId);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? Email => GetPrincipal()?.FindFirstValue(ClaimTypes.Email);

    public string? DisplayName => GetPrincipal()?.FindFirstValue(ClaimTypes.Name);
}
