using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PasteWin.Core;
using PasteWin.Storage;
using PasteWin.Windows;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace PasteWin.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer refresh;
    private readonly MediaPlayer copySound = new();
    private HistoryLibrary? library;
    private ClipboardMonitor? monitor;
    private TextCapture? capture;
    private Action? restoreCapture;
    private readonly System.Threading.SemaphoreSlim writeClipboard = new(1);
    private int searchVersion;

    public MainWindow()
    {
        outsideClickCallback = OnRackMouse;
        refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        InitializeComponent();
        copySound.Open(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "copy-beep.mp3")));
        RefreshAppearance();
        SourceInitialized += (_, _) =>
        {
            RefreshAppearance();
            var handle = new WindowInteropHelper(this).Handle;
            ExcludeRackFromTaskSwitching(handle);
            HwndSource.FromHwnd(handle)?.AddHook(RackWindowMessage);
        };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        refresh.Tick += async (_, _) =>
        {
            refresh.Stop();
            await RefreshResults();
        };
        Deactivated += OnRackDeactivated;
        Closed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsPreferenceChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            StopRackAnimation();
            StopWatchingOutsideClicks();
            StopScrollAnimation();
            refresh.Stop();
            monitor?.Dispose();
            copySound.Close();
        };
    }

    private void OnWindowsPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(RefreshAppearance);

    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(RefreshAppearance);
    }

    private void RefreshAppearance() => FluentAppearance.Refresh(this, FluentAppearance.Material.Acrylic);

    internal async Task<bool> OpenLibrary()
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PasteWin");
            var opened = await Task.Run(() =>
            {
                Directory.CreateDirectory(directory);
                return new HistoryLibrary(Path.Combine(directory, "history.db"), TimeProvider.System);
            });
            if (Dispatcher.HasShutdownStarted)
                return false;

            library = opened;
            capture = new TextCapture(new CapturePolicy(false, []), opened, TimeProvider.System);
            restoreCapture?.Invoke();
            monitor = new ClipboardMonitor(capture,
                () => Dispatcher.BeginInvoke(() =>
                {
                    PlayCopySound();
                    QueueRefresh();
                }),
                () => Dispatcher.BeginInvoke(() => Status.Text = "A clipboard update could not be saved."));
            await LoadBoards();
            await RefreshResults();
            return !Dispatcher.HasShutdownStarted;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Status.Text = "Clipboard capture could not start.";
            return false;
        }
    }

    public void PauseCapture(DateTimeOffset? until)
    {
        restoreCapture = () => capture?.Pause(until);
        restoreCapture();
    }

    public void ResumeCapture()
    {
        restoreCapture = null;
        capture?.Resume();
    }

    private void QueryChanged(object sender, RoutedEventArgs e) => QueueRefresh();

    private void QueueRefresh()
    {
        searchVersion++;
        refresh.Stop();
        refresh.Start();
    }

    private async Task RefreshResults()
    {
        if (library is not { } current)
            return;

        int version = ++searchVersion;
        var query = Query.Text;
        var source = SourceFilter.Text.Trim();
        var boardId = SelectedBoard.Id;
        DateTimeOffset? from = SinceFilter.SelectedDate is { } day ? new DateTimeOffset(day) : null;
        try
        {
            var rows = await Task.Run(() => current.Search(query, source, from, boardId: boardId));
            if (version != searchVersion)
                return;

            bool clipsHadFocus = Results.IsKeyboardFocusWithin;
            var selected = Results.SelectedItems.Cast<HistoryEntry>().Select(entry => entry.Id).ToHashSet();
            StopScrollAnimation();
            Results.ItemsSource = rows;
            foreach (var entry in rows.Where(entry => selected.Contains(entry.Id)))
                Results.SelectedItems.Add(entry);
            if (clipsHadFocus && IsActive && !dismissingRack)
                FocusSelectedClip();

            if (rows.Count == 0)
                Status.Text = query.Length != 0 ? "No matching clips." :
                    boardId is null ? "Clipboard history is empty." : "No clips on this pinboard.";
            else if (Status.Text is "Clipboard history is empty." or "No matching clips." or "No clips on this pinboard.")
                Status.Text = "";
        }
        catch (InvalidOperationException)
        {
            Status.Text = "History could not be read.";
        }
    }

    private async Task CopySelected(IEnumerable<HistoryEntry> selection, bool plainText = false, bool dismissOnSuccess = false)
    {
        if (library is not { } current)
            return;

        var entries = selection.ToArray();
        if (entries.Length == 0)
            return;

        if ((plainText || entries.Length > 1) && entries.Any(entry => entry.IsImage))
        {
            Status.Text = "Select one image and use Copy to put it on the clipboard.";
            return;
        }

        bool filesOnly = entries.All(entry => entry.IsFileReference);
        if (entries.Any(entry => entry.IsFileReference) && (plainText || !filesOnly))
        {
            Status.Text = "Use Copy with a selection of file references to paste into File Explorer.";
            return;
        }

        if (!writeClipboard.Wait(0))
            return;

        var handle = new WindowInteropHelper(this).Handle;
        try
        {
            var result = await Task.Run(() =>
            {
                if (filesOnly)
                {
                    var paths = new List<string>();
                    foreach (var entry in entries)
                    {
                        if (current.ReadContent(entry.Id)?.Paths is not { } saved)
                            return ClipboardWriteResult.Failed;

                        paths.AddRange(saved);
                    }
                    return WindowsClipboard.WriteFiles(handle, paths.Distinct(StringComparer.Ordinal).ToArray());
                }

                if (entries.Length == 1 && !plainText)
                {
                    var content = current.ReadContent(entries[0].Id);
                    if (content is null)
                        return ClipboardWriteResult.Failed;

                    return content.Png is { } image ? WindowsClipboard.WriteImage(handle, image) :
                        WindowsClipboard.WriteText(handle, content.Text, content.Html, content.Rtf);
                }

                var output = new System.Text.StringBuilder();
                for (int index = 0; index < entries.Length; index++)
                {
                    var text = current.ReadText(entries[index].Id);
                    if (text is null)
                        return ClipboardWriteResult.Failed;

                    if (index > 0)
                        output.AppendLine();

                    if (output.Length + text.Length >= CapturePolicy.MaxTextBytes / 2)
                        return ClipboardWriteResult.InvalidText;

                    output.Append(text);
                }

                return WindowsClipboard.WriteText(handle, output.ToString());
            });
            Status.Text = result switch
            {
                ClipboardWriteResult.Copied => DescribeCopiedRows(entries),
                ClipboardWriteResult.Busy => "Clipboard is busy. Try copying again.",
                ClipboardWriteResult.InvalidText => "The selection is too large or contains invalid text.",
                ClipboardWriteResult.UnavailableFiles => "A file is missing, no longer local, or the combined selection is too large.",
                _ => "The selection could not be copied.",
            };

            if (result == ClipboardWriteResult.Copied)
            {
                PlayCopySound();
                if (dismissOnSuccess && IsActive)
                    DismissRack();
            }
        }
        catch (Exception error) when (error is InvalidOperationException or TypeInitializationException)
        {
            Status.Text = "The selection could not be copied.";
        }
        finally
        {
            writeClipboard.Release();
        }
    }

    private void PlayCopySound()
    {
        try
        {
            copySound.Stop();
            copySound.Play();
        }
        catch (InvalidOperationException error)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    private static string DescribeCopiedRows(HistoryEntry[] entries)
    {
        var labels = entries.Take(3).Select(entry =>
        {
            var title = string.Join(" ", entry.Title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var text = new System.Globalization.StringInfo(title);
            if (text.LengthInTextElements > 36)
                title = text.SubstringByTextElements(0, 36) + "…";

            return title.Length == 0 ? "(empty text)" : $"“{title}”";
        });
        var listed = string.Join(", ", labels);
        if (entries.Length == 1)
            return $"Copied {listed} to the clipboard.";

        var remaining = entries.Length > 3 ? $" and {entries.Length - 3} more" : "";
        return $"Copied {entries.Length} rows to the clipboard ({listed}{remaining}).";
    }

    private IEnumerable<HistoryEntry> SelectedInOrder() =>
        Results.Items.Cast<HistoryEntry>().Where(entry => Results.SelectedItems.Contains(entry));

    private async void CopyClick(object sender, RoutedEventArgs e) => await CopySelected(SelectedInOrder());

    private async void CopyPlainClick(object sender, RoutedEventArgs e) => await CopySelected(SelectedInOrder(), plainText: true);

    private async void ResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject target &&
            System.Windows.Controls.ItemsControl.ContainerFromElement(Results, target) is System.Windows.Controls.ListBoxItem item &&
            item.DataContext is HistoryEntry entry)
            await CopySelected([entry]);
    }

    private void FocusSelectedClip()
    {
        if (Results.Items.Count == 0)
        {
            Results.Focus();
            return;
        }

        if (Results.SelectedIndex < 0)
            Results.SelectedIndex = 0;
        FocusClipAt(Results.SelectedIndex);
    }

    private void FocusClipAt(int index)
    {
        var clip = Results.Items[index];
        Results.ScrollIntoView(clip);
        Results.UpdateLayout();
        if (Results.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement card)
            card.Focus();
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Results.IsKeyboardFocusWithin &&
            (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) &&
            Results.SelectedItem is HistoryEntry entry &&
            Results.ItemContainerGenerator.ContainerFromItem(entry) is System.Windows.Controls.ListBoxItem card)
        {
            OpenClipMenu(card, entry, System.Windows.Controls.Primitives.PlacementMode.Top);
        }
        else if (e.Key == Key.Escape && !BoardFilter.IsDropDownOpen && !SinceFilter.IsDropDownOpen)
        {
            DismissRack();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            Query.Focus();
            Query.SelectAll();
        }
        else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None && Query.IsKeyboardFocusWithin &&
                 Results.Items.Count > 0)
        {
            FocusSelectedClip();
        }
        else if ((e.Key is Key.Left or Key.Right or Key.Up or Key.Down) && Keyboard.Modifiers == ModifierKeys.None &&
                 Results.IsKeyboardFocusWithin && Results.Items.Count > 0)
        {
            int step = e.Key is Key.Left or Key.Up ? -1 : 1;
            int index = Results.SelectedIndex < 0 ? 0 : Math.Clamp(Results.SelectedIndex + step, 0, Results.Items.Count - 1);
            Results.SelectedIndex = index;
            FocusClipAt(index);
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D9)
        {
            e.Handled = true;
            await CopySelected(Results.Items.Cast<HistoryEntry>().Skip(e.Key - Key.D1).Take(1));
        }
        else if (e.Key == Key.Enter && Results.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await CopySelected(SelectedInOrder(), dismissOnSuccess: true);
        }
        else if (e.Key == Key.F2)
        {
            e.Handled = true;
            await EditSelected(true);
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E)
        {
            e.Handled = true;
            await EditSelected(false);
        }
        else if (e.Key == Key.Space && Results.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await EditSelected(false, preview: true);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private async void RenameClick(object sender, RoutedEventArgs e) => await EditSelected(true);

    private async void EditClick(object sender, RoutedEventArgs e) => await EditSelected(false);

    private Task EditSelected(bool rename, bool preview = false) =>
        Results.SelectedItem is HistoryEntry entry ? EditEntry(entry, rename, preview) : Task.CompletedTask;

    private async Task EditEntry(HistoryEntry entry, bool rename, bool preview = false)
    {
        if (library is not { } current)
            return;

        try
        {
            var content = rename ? null : await Task.Run(() => current.ReadContent(entry.Id));
            if (content?.Paths is not null && !preview)
            {
                Status.Text = "Use Rename to change the title of a file reference.";
                return;
            }
            if (preview && content?.Paths is [var imagePath])
            {
                var filePreview = await Task.Run(() => LocalImagePreview.Load(imagePath, 900));
                if (filePreview is not null)
                {
                    ShowImagePreview(filePreview, entry.Title, imagePath);
                    return;
                }
            }
            if (content?.Png is { } png)
            {
                if (!preview)
                {
                    Status.Text = "Use Rename to change the title of an image.";
                    return;
                }

                var bitmap = await Task.Run(() => ClipImageConverter.Decode(png));
                if (bitmap is not null)
                    ShowImagePreview(bitmap, entry.Title);
                return;
            }
            var value = rename ? entry.Title : content?.Paths is { } paths
                ? string.Join(Environment.NewLine, paths) : content?.Text;
            if (value is null)
                return;

            var editor = new System.Windows.Controls.TextBox
            {
                Text = value, Padding = new Thickness(8), AcceptsReturn = !rename,
                IsReadOnly = preview,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = rename ? System.Windows.Controls.ScrollBarVisibility.Disabled
                    : System.Windows.Controls.ScrollBarVisibility.Auto,
                MaxLength = rename ? 256 : CapturePolicy.MaxTextBytes / 2 - 1,
            };
            var action = CreateDialogButton(preview ? "Close" : "Save", primary: !preview);
            action.IsDefault = rename || preview;
            action.IsCancel = preview;
            var footer = CreateDialogFooter(action, showCancel: !preview);
            var layout = new System.Windows.Controls.DockPanel { Margin = new Thickness(16) };
            System.Windows.Controls.DockPanel.SetDock(footer, System.Windows.Controls.Dock.Bottom);
            layout.Children.Add(footer);
            if (preview && content?.Paths is null)
                AddPreviewAdornment(layout, value);
            layout.Children.Add(editor);
            var dialog = new Window
            {
                Owner = this, Title = preview ? "Clip preview" : rename ? "Rename clip" : "Edit clip text",
                Content = layout, Width = 410, Height = rename ? 150 : 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            FluentAppearance.AttachDialog(dialog);
            FluentAppearance.StyleTextField(editor);
            if (!preview)
                action.Click += (_, _) => dialog.DialogResult = true;
            dialog.Loaded += (_, _) => { editor.Focus(); editor.SelectAll(); };
            if (dialog.ShowDialog() != true || preview)
                return;

            var updated = editor.Text;
            var convert = !rename && content?.HasFormatting == true && updated != value;
            if (convert && !ShowPrompt(this, "Save as plain text?",
                    "Saving the edited clip will remove its original formatting.", "Save as plain text"))
                return;

            if (await Task.Run(() => current.Edit(entry.Id, rename ? updated : null, rename ? null : updated, convert)))
                await RefreshResults();
            else
                Status.Text = "The clip could not be saved.";
        }
        catch (InvalidOperationException)
        {
            Status.Text = "The clip could not be edited.";
        }
    }

    private System.Windows.Controls.Button CreateDialogButton(string label, bool primary = false, bool destructive = false)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = label,
            Style = (Style)FindResource("RackButton"),
            Height = 32,
            MinWidth = 76,
        };
        if (primary || destructive)
        {
            var background = destructive ? "FluentDanger" : "FluentPrimary";
            button.Tag = destructive ? "Destructive" : "Primary";
            button.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, background);
            button.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,
                destructive ? "FluentOnDanger" : "FluentOnPrimary");
            button.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, background);
        }
        return button;
    }

    private System.Windows.Controls.StackPanel CreateDialogFooter(System.Windows.Controls.Button action, bool showCancel,
        bool cancelIsDefault = false)
    {
        var footer = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        if (showCancel)
        {
            var cancel = CreateDialogButton("Cancel");
            cancel.IsCancel = true;
            cancel.IsDefault = cancelIsDefault;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            footer.Children.Add(cancel);
        }
        footer.Children.Add(action);
        return footer;
    }

    private bool ShowPrompt(Window owner, string heading, string message, string? confirmLabel = null,
        bool destructive = false)
    {
        bool confirmation = confirmLabel is not null;
        var action = CreateDialogButton(confirmLabel ?? "Close", primary: true, destructive: destructive);
        action.IsDefault = !confirmation;
        action.IsCancel = !confirmation;
        var footer = CreateDialogFooter(action, showCancel: confirmation, cancelIsDefault: true);
        var content = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = heading,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        var description = new System.Windows.Controls.TextBlock
        {
            Text = message,
            FontSize = 14,
            Margin = new Thickness(0, 8, 0, 4),
            TextWrapping = TextWrapping.Wrap,
        };
        description.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "FluentSecondary");
        content.Children.Add(description);
        content.Children.Add(footer);

        var dialog = new Window
        {
            Owner = owner,
            Title = "PasteWin",
            Content = content,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        System.Windows.Automation.AutomationProperties.SetName(dialog, heading);
        FluentAppearance.AttachDialog(dialog);
        if (confirmation)
            action.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => footer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        return dialog.ShowDialog() == true;
    }

    private void AddPreviewAdornment(System.Windows.Controls.DockPanel layout, string text)
    {
        var value = text.Trim();
        if (value.Length <= 2048 && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            var button = CreateDialogButton("Open link");
            button.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 0, 8);
            button.Click += (_, _) =>
            {
                try
                {
                    using var browser = System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    ShowPrompt(Window.GetWindow(button) ?? this, "Couldn’t open the link",
                        "Windows couldn’t open this link in your browser.");
                }
            };
            System.Windows.Controls.DockPanel.SetDock(button, System.Windows.Controls.Dock.Top);
            layout.Children.Add(button);
            return;
        }

        var hex = value.AsSpan();
        bool prefixed = hex.StartsWith("#");
        if (prefixed)
            hex = hex[1..];

        if (hex.Length != 6 ||
            (!prefixed && hex.IndexOfAny("abcdefABCDEF") < 0) ||
            !int.TryParse(hex, System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out int color))
            return;

        var swatch = new System.Windows.Controls.Border
        {
            Height = 88,
            Margin = new Thickness(0, 0, 0, 12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)),
        };
        swatch.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "FluentStroke");
        System.Windows.Automation.AutomationProperties.SetName(swatch, $"Color #{color:X6}");
        System.Windows.Controls.DockPanel.SetDock(swatch, System.Windows.Controls.Dock.Top);
        layout.Children.Add(swatch);
    }

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (SelectedBoard.Id is { } board && library is { } current)
        {
            var ids = SelectedInOrder().Select(entry => entry.Id).ToArray();
            await RunBoardChange(() => { current.Unpin(board, ids); return board; });
        }
        else if (Results.SelectedItem is HistoryEntry entry)
            await Delete(entry.Id);
    }

    private async void EraseClick(object sender, RoutedEventArgs e)
    {
        if (ShowPrompt(this, "Erase clipboard history?",
                "This permanently removes clips stored only in history. Pinboard clips and the current system clipboard are kept.",
                "Erase history", destructive: true))
            await Delete(null);
    }

    private async Task Delete(Guid? id)
    {
        if (library is not { } current)
            return;

        // Invalidate pending capture before clearing the library so an old update cannot return.
        if (id is null)
            capture?.Pause();

        try
        {
            await Task.Run(() => current.Delete(id));
            await RefreshResults();
        }
        catch (InvalidOperationException)
        {
            Status.Text = "History could not be deleted.";
        }
        finally
        {
            if (id is null)
            {
                if (restoreCapture is { } restore)
                    restore();
                else
                    capture?.Resume();
            }
        }
    }
}



