using System.Windows;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Editing;
using FrameForge.Application.Planning;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Desktop.ViewModels;
using FrameForge.Desktop.Views;
using FrameForge.Infrastructure.Logging;
using FrameForge.Infrastructure.Processes;
using FrameForge.Infrastructure.Storage;
using FrameForge.Infrastructure.System;
using FrameForge.Multimedia.Editing;
using FrameForge.Multimedia.Execution;
using FrameForge.Multimedia.Hardware;
using FrameForge.Multimedia.Parsing;
using FrameForge.Multimedia.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace FrameForge.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;
    private int _isShowingUnhandledDialog;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var logger = _serviceProvider.GetRequiredService<ILoggingService>();
        logger.Info("FrameForge starting up...");

        DispatcherUnhandledException += (_, args) =>
        {
            logger.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
            if (Interlocked.CompareExchange(ref _isShowingUnhandledDialog, 1, 0) == 0)
            {
                try
                {
                    MessageBox.Show($"Đã xảy ra lỗi không mong muốn:\n{args.Exception.Message}", "FrameForge", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    Interlocked.Exchange(ref _isShowingUnhandledDialog, 0);
                }
            }
        };

        try
        {
            var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
            var mainWindow = new MainWindow(mainVm, logger);
            MainWindow = mainWindow;
            mainWindow.WindowState = WindowState.Normal;
            mainWindow.ShowInTaskbar = true;
            mainWindow.Show();
            mainWindow.Activate();
            logger.Info("MainWindow shown.");

            await mainVm.InitializeAsync();
            logger.Info("MainViewModel initialized.");

            if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--capture-ui", StringComparison.OrdinalIgnoreCase))
            {
                await CaptureRealScreenshotsAsync(mainWindow, mainVm, e.Args[1]);
                Shutdown(0);
            }
        }
        catch (Exception ex)
        {
            logger.Error("Fatal startup exception", ex);
            MessageBox.Show($"Lỗi khởi động FrameForge:\n{ex}", "FrameForge", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services.ThemeAndLocalizationManager.UnsubscribeSystemEvents();
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static async Task CaptureRealScreenshotsAsync(MainWindow window, MainViewModel vm, string outputDir)
    {
        System.IO.Directory.CreateDirectory(outputDir);
        var originalTheme = vm.ActiveTheme;

        async Task SnapAsync(string nav, string theme, string fileName)
        {
            await vm.NavigateCommand.ExecuteAsync(nav);
            await vm.SetThemeCommand.ExecuteAsync(theme);
            window.UpdateLayout();
            await Task.Delay(350);
            await window.Dispatcher.InvokeAsync(() =>
            {
                window.UpdateLayout();
                int w = Math.Max(1, (int)Math.Round(window.ActualWidth));
                int h = Math.Max(1, (int)Math.Round(window.ActualHeight));
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(window);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var fs = System.IO.File.Create(System.IO.Path.Combine(outputDir, fileName));
                encoder.Save(fs);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        await SnapAsync("Compress", "Light", "compress_light.png");
        await SnapAsync("Compress", "Dark", "compress_dark.png");
        await SnapAsync("CutSplit", "Dark", "cutsplit_dark.png");
        await SnapAsync("Settings", "Light", "settings_light.png");
        await SnapAsync("Settings", "Dark", "settings_dark.png");

        await vm.SetThemeCommand.ExecuteAsync(originalTheme.ToString());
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
        services.AddSingleton<IEditingProbeService, EditingProbeService>();
        services.AddSingleton<ISegmentValidationService, SegmentValidationService>();
        services.AddSingleton<IDetectionService, DetectionService>();
        services.AddSingleton(new EditingCommandFactory
        {
            BuildLosslessCut = EditingCommandBuilder.BuildLosslessCutArguments,
            BuildHybridLeading = EditingCommandBuilder.BuildHybridLeadingPartArguments,
            BuildConcatStdin = EditingCommandBuilder.BuildConcatStdinArguments,
            BuildConcatManifest = EditingCommandBuilder.BuildConcatManifestText
        });

        // Application
        services.AddSingleton<CompressionPlanner>();
        services.AddSingleton<PresetService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<JobExecutionService>();
        services.AddSingleton<SplitExecutionService>();
        services.AddSingleton<ConcatExecutionService>();
        services.AddSingleton<QueueManager>();

        // ViewModels
        services.AddSingleton<CompressViewModel>();
        services.AddSingleton<CutSplitViewModel>();
        services.AddSingleton<ConvertViewModel>();
        services.AddSingleton<QueueViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
    }
}
