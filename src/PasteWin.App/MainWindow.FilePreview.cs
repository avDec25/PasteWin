using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PasteWin.Storage;
using PasteWin.Windows;
using Image = System.Windows.Controls.Image;

namespace PasteWin.App;

public partial class MainWindow
{
    private readonly SemaphoreSlim filePreviewWorkers = new(2);
    private readonly Dictionary<Image, CancellationTokenSource> filePreviewRequests = [];

    private async void FileThumbnailLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
            await LoadFileThumbnail(image);
    }

    private async void FileThumbnailContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true } image)
            await LoadFileThumbnail(image);
    }

    private void FileThumbnailUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
            ClearFileThumbnail(image);
    }

    private void ClearFileThumbnail(Image image)
    {
        if (filePreviewRequests.Remove(image, out var request))
            request.Cancel();

        image.Source = null;
        image.Tag = null;
    }

    private async Task LoadFileThumbnail(Image image)
    {
        ClearFileThumbnail(image);
        if (library is not { } current || image.DataContext is not HistoryEntry { IsFileReference: true } entry)
            return;

        using var request = new CancellationTokenSource();
        filePreviewRequests.Add(image, request);
        try
        {
            await filePreviewWorkers.WaitAsync(request.Token);
            BitmapSource? preview;
            try
            {
                preview = await Task.Run(() =>
                {
                    var path = current.ReadSingleFilePath(entry.Id);
                    return path is null ? null : LocalImagePreview.Load(path, 280);
                }, request.Token);
            }
            finally
            {
                filePreviewWorkers.Release();
            }

            if (preview is not null && !request.IsCancellationRequested &&
                image.IsLoaded && ReferenceEquals(image.DataContext, entry))
            {
                image.Source = preview;
                image.Tag = "Ready";
            }
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException)
        {
            // A recycled card or unavailable preview keeps its filename visible.
        }
        finally
        {
            if (filePreviewRequests.TryGetValue(image, out var active) && ReferenceEquals(active, request))
                filePreviewRequests.Remove(image);
        }
    }

    private void ShowImagePreview(BitmapSource source, string title, string? path = null)
    {
        var image = new Image
        {
            Source = source, Stretch = System.Windows.Media.Stretch.Uniform,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12),
        };
        var dialog = new Window
        {
            Owner = this, Title = path is null ? title : $"File reference — {title}", Width = 680, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = image,
        };
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        FluentAppearance.AttachDialog(dialog);
        dialog.ShowDialog();
    }
}
