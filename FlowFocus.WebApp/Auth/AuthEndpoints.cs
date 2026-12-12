using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;

namespace FlowFocus.WebApp.Auth;

public sealed record AuthUserInfoResponse(
    bool IsAuthenticated,
    Guid? UserId,
    string? Email,
    string? DisplayName,
    string? AvatarUrl);

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/auth");

        group.MapGet("/login-google", async (
            HttpContext context,
            IAuthenticationSchemeProvider schemeProvider,
            string? returnUrl) =>
        {
            var googleScheme = await schemeProvider.GetSchemeAsync(GoogleDefaults.AuthenticationScheme);
            if (googleScheme is null)
            {
                return Results.Problem(
                    detail: "Google OAuth is not configured. Set Authentication:Google:ClientId and Authentication:Google:ClientSecret.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var safeReturnUrl = NormalizeLocalReturnUrl(returnUrl);
            var properties = new AuthenticationProperties
            {
                RedirectUri = safeReturnUrl
            };

            return Results.Challenge(properties, [GoogleDefaults.AuthenticationScheme]);
        });

        group.MapMethods("/logout", [HttpMethods.Get, HttpMethods.Post], async (
            HttpContext context,
            string? returnUrl) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect(NormalizeLocalReturnUrl(returnUrl));
        });

        group.MapGet("/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Ok(new AuthUserInfoResponse(false, null, null, null, null));
            }

            var rawUserId = user.FindFirstValue(FlowFocusClaimTypes.UserId);
            Guid? userId = Guid.TryParse(rawUserId, out var parsed) ? parsed : null;

            return Results.Ok(new AuthUserInfoResponse(
                IsAuthenticated: true,
                UserId: userId,
                Email: user.FindFirstValue(ClaimTypes.Email),
                DisplayName: user.FindFirstValue(ClaimTypes.Name),
                AvatarUrl: user.FindFirstValue(FlowFocusClaimTypes.AvatarUrl)));
        });

        return endpoints;
    }

    private static string NormalizeLocalReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        if (returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\"))
        {
            return returnUrl;
        }

        return "/";
    }
}
