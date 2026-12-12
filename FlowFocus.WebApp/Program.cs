using System.Security.Claims;
using FlowFocus.Blazor.Layout;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Data.Auth;
using FlowFocus.WebApp;
using FlowFocus.WebApp.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
_ = builder.Services.AddMudServices()
    .AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddHttpContextAccessor();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
builder.Services.AddScoped<ICurrentUserService, WebCurrentUserService>();

var authBuilder = builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(options =>
    {
        options.Cookie.Name = "FlowFocus.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        options.LoginPath = "/auth/login-google";
        options.LogoutPath = "/auth/logout";
    });

var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    authBuilder.AddGoogle(options =>
    {
        options.ClientId = googleClientId;
        options.ClientSecret = googleClientSecret;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.Scope.Add("profile");
        options.Scope.Add("email");
        options.Events.OnCreatingTicket = async ctx =>
        {
            var sub = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var email = ctx.Principal?.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(email))
            {
                ctx.Fail("Google account did not provide required sub or email claims.");
                return;
            }

            var name = ctx.Principal?.FindFirstValue(ClaimTypes.Name);
            string? avatarUrl = null;
            if (ctx.User.TryGetProperty("picture", out var pictureProp))
            {
                avatarUrl = pictureProp.GetString();
            }

            var accountService = ctx.HttpContext.RequestServices.GetRequiredService<IUserAccountService>();
            var appUser = await accountService.GetOrCreateGoogleUserAsync(
                sub, email, name, avatarUrl, ctx.HttpContext.RequestAborted);

            ctx.Identity?.AddClaim(new Claim(FlowFocusClaimTypes.UserId, appUser.Id.ToString("D")));
            if (!string.IsNullOrWhiteSpace(appUser.AvatarUrl))
            {
                ctx.Identity?.AddClaim(new Claim(FlowFocusClaimTypes.AvatarUrl, appUser.AvatarUrl));
            }
        };
    });
}

var dataDirectory = builder.Configuration["Storage:DataDirectory"];
if (string.IsNullOrWhiteSpace(dataDirectory))
{
    dataDirectory = Path.Combine(builder.Environment.ContentRootPath, "data");
}

_ = builder.Services.AddWebDataLayer(dataDirectory);
_ = builder.Services.AddHostedService<TodoDayRolloverHostedService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapAuthEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(MainLayout).Assembly);

// Инициализация центральной auth.db и fallback-БД
app.Services.InitializeWebDatabases();
app.Services.GetRequiredService<IAppInitializationService>().MarkInitialized();

app.Run();

public partial class Program;