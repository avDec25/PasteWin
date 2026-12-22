using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PasteWin.Storage;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Label = System.Windows.Controls.Label;
using TextBox = System.Windows.Controls.TextBox;

namespace PasteWin.App;

public partial class MainWindow
{
    private static readonly BoardChoice History = new(null, "History", "Transparent");
    private BoardChoice SelectedBoard => BoardFilter.SelectedItem as BoardChoice ?? History;

    private async Task LoadBoards(Guid? selectedId = null)
    {
        if (library is not { } current)
            return;

        var boards = await Task.Run(current.ListBoards);
        var choices = new[] { History }.Concat(boards.Select(board => new BoardChoice(board.Id, board.Name, board.Color))).ToArray();
        BoardFilter.ItemsSource = choices;
        BoardFilter.SelectedItem = choices.FirstOrDefault(choice => choice.Id == selectedId) ?? History;
    }

    private void BoardChanged(object sender, RoutedEventArgs e)
    {
        QueueRefresh();
    }

    private void PinClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || library is null)
            return;

        var ids = SelectedInOrder().Select(entry => entry.Id).ToArray();
        if (ids.Length == 0)
        {
            Status.Text = "Select a clip to pin.";
            return;
        }

        var menu = new ContextMenu();
        AddPinDestinations(menu, ids);
        OpenMenu(button, menu);
    }

    private void AddPinDestinations(ItemsControl menu, Guid[] ids, Guid? excludeBoard = null)
    {
        if (library is not { } current)
            return;

        var choices = BoardFilter.Items.Cast<BoardChoice>()
            .Where(board => board.Id.HasValue && board.Id != excludeBoard);
        foreach (var choice in choices)
        {
            AddMenuItem(menu, choice.Name, async () =>
            {
                var destination = choice.Id!.Value;
                int count = 0;
                await RunBoardChange(() =>
                {
                    count = current.Pin(destination, ids);
                    return destination;
                }, () => count switch
                {
                    0 => "No clips could be pinned.",
                    1 => $"Pinned 1 clip to {choice.Name}.",
                    _ => $"Pinned {count} clips to {choice.Name}.",
                });
            });
        }

        AddMenuItem(menu, "New pinboard", () => EditBoard(null, ids));
    }

    private void AddBoardActions(ContextMenu menu)
    {
        if (library is not { } current)
            return;

        var selected = SelectedBoard;
        AddMenuItem(menu, "New pinboard", () => EditBoard(null, []), glyph: "\uE710");
        if (selected.Id is { } id)
        {
            AddMenuItem(menu, "Rename or change color", () => EditBoard(selected, []), glyph: "\uE70F");
            var position = BoardFilter.SelectedIndex;
            AddMenuItem(menu, "Move earlier", () => RunBoardChange(() => { current.MoveBoard(id, -1); return id; }),
                enabled: position > 1, glyph: "\uE74A");
            AddMenuItem(menu, "Move later", () => RunBoardChange(() => { current.MoveBoard(id, 1); return id; }),
                enabled: position < BoardFilter.Items.Count - 1, glyph: "\uE74B");
            AddMenuItem(menu, "Permanently delete pinboard…", () => ConfirmDeleteBoard(current, id, selected.Name),
                glyph: "\uE74D", destructive: true);
        }

        if (Results.SelectedItem is HistoryEntry entry)
        {
            if (selected.Id is not null && entry.InHistory)
                AddMenuItem(menu, "Show selected clip in history", () => ShowClip(entry.Id, null), glyph: "\uE81C");
            else if (selected.Id is null && entry.BoardId is { } board)
                AddMenuItem(menu, "Show selected clip on its pinboard", () => ShowClip(entry.Id, board), glyph: "\uE718");
        }
    }

    private async Task ShowClip(Guid id, Guid? board)
    {
        BoardFilter.SelectedItem = BoardFilter.Items.Cast<BoardChoice>().FirstOrDefault(item => item.Id == board) ?? History;
        Query.Clear();
        SourceFilter.Clear();
        SinceFilter.SelectedDate = null;
        refresh.Stop();
        await RefreshResults();
        var match = Results.Items.Cast<HistoryEntry>().FirstOrDefault(item => item.Id == id);
        if (match is not null)
        {
            Results.SelectedItem = match;
            Results.ScrollIntoView(match);
        }
        else
        {
            Status.Text = "The clip is outside the visible results.";
        }
    }

    private async Task EditBoard(BoardChoice? board, Guid[] clips)
    {
        if (library is not { } current)
            return;

        var name = new TextBox
        {
            Text = board?.Name ?? "", MaxLength = 64,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 4, 0, 8),
        };
        var palette = PinboardPalette.Colors.Keys
            .Select(name => new BoardChoice(null, name, name)).ToArray();
        var color = new ComboBox
        {
            Style = (Style)FindResource("FluentPicker"), Height = 32, MaxDropDownHeight = 420,
            ItemTemplate = (DataTemplate)FindResource("PinboardChoiceTemplate"),
            ItemsSource = palette, SelectedValuePath = nameof(BoardChoice.Color),
            SelectedValue = board?.Color ?? ChooseNewBoardColor(),
            Margin = new Thickness(0, 4, 0, 0),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(color, ScrollBarVisibility.Hidden);
        var save = CreateDialogButton("Save", primary: true);
        save.IsDefault = true;
        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(new Label { Content = "_Name", Target = name, Padding = new Thickness(0) });
        content.Children.Add(name);
        content.Children.Add(new Label { Content = "_Color", Target = color, Padding = new Thickness(0) });
        content.Children.Add(color);
        content.Children.Add(CreateDialogFooter(save, showCancel: true));
        var dialog = new Window
        {
            Owner = this, Title = board is null ? "New pinboard" : "Edit pinboard",
            Content = content, Width = 320, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        FluentAppearance.AttachDialog(dialog);
        FluentAppearance.StyleTextField(name);
        save.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(name.Text)) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        if (dialog.ShowDialog() != true)
            return;

        var newName = name.Text;
        var newColor = (string)color.SelectedValue;
        await RunBoardChange(() =>
        {
            var id = current.SaveBoard(board?.Id, newName, newColor);
            if (id is not { } saved)
                throw new InvalidOperationException("Pinboard could not be saved.");

            if (clips.Length > 0)
                current.Pin(saved, clips);
            return saved;
        });
    }

    private async Task ConfirmDeleteBoard(HistoryLibrary current, Guid id, string name)
    {
        if (!ShowPrompt(this, $"Permanently delete “{name}”?",
                "Clips stored only on this pinboard will be deleted. Clips still in clipboard history will stay there.",
                "Delete pinboard", destructive: true))
            return;

        await RunBoardChange(() =>
        {
            current.DeleteBoard(id);
            return null;
        }, () => $"Deleted pinboard “{name}”.");
    }

    private async Task RunBoardChange(Func<Guid?> change, Func<string>? message = null)
    {
        try
        {
            var board = await Task.Run(change);
            await LoadBoards(board);
            await RefreshResults();
            if (message is not null)
                Status.Text = message();
        }
        catch (InvalidOperationException)
        {
            Status.Text = "The pinboard change could not be saved.";
        }
    }

    private static void AddMenuItem(ItemsControl menu, string title, Func<Task> action, bool enabled = true,
        string? glyph = null, bool destructive = false)
    {
        var item = new MenuItem { Header = title, IsEnabled = enabled };
        if (destructive)
            item.Tag = "Destructive";
        if (glyph is not null)
            item.Icon = MenuIcon(glyph);
        item.Click += async (_, _) => await action();
        menu.Items.Add(item);
    }

    private static TextBlock MenuIcon(string glyph) => new()
    {
        Text = glyph, FontSize = 14, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"),
    };

    private static void OpenMenu(FrameworkElement target, ContextMenu menu, PlacementMode position = PlacementMode.Bottom)
    {
        if (target.TryFindResource("FluentContextMenu") is Style style)
            menu.Style = style;

        // Popup content uses its own visual tree. Carry the current rack palette into it.
        foreach (var key in new[] { "FluentMenuSurface", "FluentMenuShadow", "FluentMenuHover", "FluentText",
                     "FluentSecondary", "FluentStroke", "FluentAccent", "FluentDangerText" })
        {
            if (target.TryFindResource(key) is { } value)
                menu.Resources[key] = value;
        }
        menu.PlacementTarget = target;
        menu.Placement = position;
        menu.Opened += (_, _) =>
        {
            menu.ApplyTemplate();
            if (menu.Template?.FindName("MenuFlyout", menu) is Border flyout)
                AnimateMenu(flyout, TranslateTransform.YProperty, position == PlacementMode.Top ? 6 : -6);
        };
        menu.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is MenuItem item && item.Template?.FindName("SubmenuFlyout", item) is Border flyout)
                AnimateMenu(flyout, TranslateTransform.XProperty, -6);
        }));
        menu.IsOpen = true;
    }

    private static void AnimateMenu(Border surface, DependencyProperty axis, double offset)
    {
        if (!SystemParameters.ClientAreaAnimation || !SystemParameters.MenuAnimation)
            return;

        var slide = new TranslateTransform();
        surface.RenderTransform = slide;
        var movement = new DoubleAnimation(offset, 0, TimeSpan.FromMilliseconds(135))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        slide.BeginAnimation(axis, movement);
        surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(100))
        {
            FillBehavior = FillBehavior.Stop,
        });
    }

    private string ChooseNewBoardColor()
    {
        var used = BoardFilter.Items.Cast<BoardChoice>().Select(board => board.Color).ToHashSet();
        var unused = PinboardPalette.Colors.Keys.Where(color => !used.Contains(color)).ToArray();
        var choices = unused.Length > 0 ? unused : PinboardPalette.Colors.Keys.ToArray();
        return choices[Random.Shared.Next(choices.Length)];
    }

    private sealed record BoardChoice(Guid? Id, string Name, string Color)
    {
        public string Outline => PinboardPalette.Colors.GetValueOrDefault(Color, "Transparent");
    }
}
