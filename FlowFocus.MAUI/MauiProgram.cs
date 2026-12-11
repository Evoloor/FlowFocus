using Microsoft.Extensions.Logging;
using FlowFocus.Blazor;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Presentation;
using MudBlazor.Services;

namespace FlowFocus.MAUI;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts => { fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"); });

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddMudServices();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        // Настройка пути к БД для разных платформ
        var dbPath = GetDatabasePath();
        
        // Настройка сервисов - используем централизованную регистрацию в FlowFocus.Data
        _ = builder.Services.AddDataLayer(dbPath);
        _ = builder.Services.AddPresentationLayer();
        
        // Фоновая инициализация БД параллельно с запуском окна и WebView2
        var app = builder.Build();
        app.Services.GetRequiredService<IAppInitializationService>().Start();
        
        return app;
    }

    private static string GetDatabasePath()
    {
        const string dbName = "flowfocus.db";
        
#if ANDROID
        var path = Path.Combine(FileSystem.AppDataDirectory, dbName);
#elif IOS || MACCATALYST
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "..", "Library", dbName);
#elif WINDOWS
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowFocus", dbName);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }
#else
        var path = dbName;
#endif
        
        return path;
    }
}
