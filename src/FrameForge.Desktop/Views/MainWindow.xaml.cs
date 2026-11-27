using System.ComponentModel;
using System.Windows;
using FrameForge.Desktop.ViewModels;

namespace FrameForge.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Closing += OnWindowClosing;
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
