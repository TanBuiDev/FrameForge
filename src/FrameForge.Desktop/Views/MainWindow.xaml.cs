using System.ComponentModel;
using System.Windows;
using FrameForge.Application.Abstractions;
using FrameForge.Desktop.ViewModels;

namespace FrameForge.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ILoggingService? _logger;

    public MainWindow(MainViewModel viewModel, ILoggingService? logger = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        DataContext = viewModel;
        Closing += OnWindowClosing;
        Loaded += (_, _) => _logger?.Info($"MainWindow Loaded: Visible={IsVisible}, State={WindowState}, Rect=({Left},{Top},{ActualWidth}x{ActualHeight}), ShowInTaskbar={ShowInTaskbar}");
        ContentRendered += (_, _) => _logger?.Info($"MainWindow ContentRendered: Visible={IsVisible}, Title='{Title}'");
        Closed += (_, _) => _logger?.Info("MainWindow Closed.");
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_viewModel.HasActiveWork)
            return;

        var result = MessageBox.Show(
            "Hiện đang có tác vụ nén/chuyển đổi video đang chạy.\nBạn có muốn hủy tác vụ và đóng ứng dụng không?",
            "FrameForge",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.No)
        {
            e.Cancel = true;
            return;
        }

        _viewModel.CancelAllActiveWork();
    }
}
