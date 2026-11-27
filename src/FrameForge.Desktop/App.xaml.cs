using System.Windows;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Planning;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Desktop.ViewModels;
using FrameForge.Desktop.Views;
using FrameForge.Infrastructure.Logging;
using FrameForge.Infrastructure.Processes;
using FrameForge.Infrastructure.Storage;
using FrameForge.Infrastructure.System;
using FrameForge.Multimedia.Execution;
using FrameForge.Multimedia.Hardware;
using FrameForge.Multimedia.Parsing;
using FrameForge.Multimedia.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace FrameForge.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        DispatcherUnhandledException += (_, args) =>
        {
            var logger = _serviceProvider?.GetService<ILoggingService>();
            logger?.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show($"Đã xảy ra lỗi không mong muốn:\n{args.Exception.Message}", "FrameForge", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
        var mainWindow = new MainWindow(mainVm);
        MainWindow = mainWindow;
        mainWindow.Show();

        await mainVm.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Infrastructure
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IJsonFileStore>(_ => new JsonFileStore());
        services.AddSingleton<ITempFileManager>(_ => new TempFileManager());
        services.AddSingleton<IDiskSpaceChecker, DiskSpaceChecker>();
        services.AddSingleton<IFFmpegLocator, FFmpegLocator>();
        services.AddSingleton<IShellService, ShellService>();
        services.AddSingleton<ILoggingService>(_ => new LoggingService());

        // Multimedia Engine
        services.AddSingleton<IFFprobeService, FFprobeService>();
        services.AddSingleton<IThumbnailService>(sp => new ThumbnailService(sp.GetRequiredService<IProcessRunner>()));
        services.AddSingleton<IEncoderDetectionService, EncoderDetectionService>();
        services.AddSingleton<IFFmpegService, FFmpegService>();
        services.AddSingleton<IOutputValidator, OutputValidator>();

        // Application
        services.AddSingleton<CompressionPlanner>();
        services.AddSingleton<PresetService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<JobExecutionService>();
        services.AddSingleton<QueueManager>();

        // ViewModels
        services.AddSingleton<CompressViewModel>();
        services.AddSingleton<ConvertViewModel>();
        services.AddSingleton<QueueViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
    }
}
