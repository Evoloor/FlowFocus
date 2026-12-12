using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Presentation;
using FlowFocus.UI;
using FlowFocus.UI.Layout;
using FlowFocus.WebApp;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

_ = builder.Services.AddDataLayer();
_ = builder.Services.AddPresentationLayer();
_ = builder.Services.AddFlowFocusUi();
_ = builder.Services.AddHostedService<TodoDayRolloverHostedService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(FfMainLayout).Assembly);

app.Services.InitializeDatabase();
app.Services.GetRequiredService<IAppInitializationService>().MarkInitialized();

app.Run();
