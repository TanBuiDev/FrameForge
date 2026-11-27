using System.Windows;
using System.Windows.Controls;
using FrameForge.Desktop.ViewModels;

namespace FrameForge.Desktop.Views;

public partial class CompressView : UserControl
{
    public CompressView()
    {
        InitializeComponent();
    }

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnFileDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] files
            && DataContext is CompressViewModel vm)
        {
            await vm.LoadDroppedFilesAsync(files);
        }
    }
}
