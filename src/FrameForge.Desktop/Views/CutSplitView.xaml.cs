using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FrameForge.Desktop.ViewModels;

namespace FrameForge.Desktop.Views;

public partial class CutSplitView : UserControl
{
    private readonly DispatcherTimer _timer;
    private bool _isPlaying;
    private bool _isUpdatingFromTimer;

    public CutSplitView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += OnPreviewTick;

        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) => ReleaseMediaPreview();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is CutSplitViewModel oldVm)
        {
            oldVm.LoadPreviewRequested -= OnLoadPreviewRequested;
            oldVm.ReleasePreviewRequested -= ReleaseMediaPreview;
            oldVm.SeekPreviewRequested -= OnSeekPreviewRequested;
        }
        if (e.NewValue is CutSplitViewModel newVm)
        {
            newVm.LoadPreviewRequested += OnLoadPreviewRequested;
            newVm.ReleasePreviewRequested += ReleaseMediaPreview;
            newVm.SeekPreviewRequested += OnSeekPreviewRequested;
        }
    }

    private void OnLoadPreviewRequested(string path)
    {
        try
        {
            PreviewPlayer.Stop();
            PreviewPlayer.Source = new Uri(path, UriKind.Absolute);
            PreviewPlayer.Position = TimeSpan.Zero;
            PreviewPlayer.Pause();
            _isPlaying = false;
        }
        catch
        {
            PreviewPlayer.Source = null;
        }
    }

    private void ReleaseMediaPreview()
    {
        _timer.Stop();
        _isPlaying = false;
        try
        {
            PreviewPlayer.Stop();
            PreviewPlayer.Close();
            PreviewPlayer.Source = null;
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private void OnSeekPreviewRequested(TimeSpan position)
    {
        try
        {
            if (PreviewPlayer.Source is not null)
                PreviewPlayer.Position = position;
        }
        catch
        {
            // Ignore seek errors on unsupported codecs (thumbnail fallback remains visible)
        }
    }

    private void OnMediaPreviewFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        // Gracefully fall back to FFmpeg-extracted thumbnail behind MediaElement
        PreviewPlayer.Source = null;
        _timer.Stop();
        _isPlaying = false;
    }

    private void OnTogglePlayClick(object sender, RoutedEventArgs e) => TogglePlay();

    private void TogglePlay()
    {
        if (PreviewPlayer.Source is null) return;
        if (_isPlaying)
        {
            PreviewPlayer.Pause();
            _timer.Stop();
            _isPlaying = false;
        }
        else
        {
            PreviewPlayer.Play();
            _timer.Start();
            _isPlaying = true;
        }
    }

    private void OnPreviewTick(object? sender, EventArgs e)
    {
        if (!_isPlaying || DataContext is not CutSplitViewModel vm) return;
        _isUpdatingFromTimer = true;
        try
        {
            vm.PlayheadSeconds = PreviewPlayer.Position.TotalSeconds;
        }
        finally
        {
            _isUpdatingFromTimer = false;
        }
    }

    private void OnSeekSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingFromTimer) return;
        OnSeekPreviewRequested(TimeSpan.FromSeconds(e.NewValue));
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
            && DataContext is CutSplitViewModel vm)
        {
            await vm.LoadDroppedFilesAsync(files);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CutSplitViewModel vm) return;
        if (Keyboard.FocusedElement is TextBox) return;

        switch (e.Key)
        {
            case Key.Space:
                TogglePlay();
                e.Handled = true;
                break;
            case Key.I:
                vm.SetInFromPlayheadCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.O:
                vm.SetOutFromPlayheadCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S:
                vm.SplitAtPlayheadCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.M:
                vm.AddMarkerAtPlayheadCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Z when Keyboard.Modifiers == ModifierKeys.Control:
                vm.UndoCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Y when Keyboard.Modifiers == ModifierKeys.Control:
                vm.RedoCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
