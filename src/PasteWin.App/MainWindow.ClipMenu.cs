using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PasteWin.Storage;
using ContextMenu = System.Windows.Controls.ContextMenu;

namespace PasteWin.App;

public partial class MainWindow
{
    private void ResultRightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject target ||
            ItemsControl.ContainerFromElement(Results, target) is not ListBoxItem { DataContext: HistoryEntry entry } card)
            return;

        Results.SelectedItems.Clear();
        card.IsSelected = true;
        card.Focus();
        OpenClipMenu(card, entry, PlacementMode.MousePoint);
        e.Handled = true;
    }

    private void OpenClipMenu(ListBoxItem card, HistoryEntry entry, PlacementMode placement)
    {
        if (library is not { } current)
            return;

        var menu = new ContextMenu();
        bool isText = !entry.IsImage && !entry.IsFileReference;
        AddMenuItem(menu, "Copy", () => CopySelected([entry]), glyph: "\uE8C8");
        if (isText)
            AddMenuItem(menu, "Copy as plain text", () => CopySelected([entry], plainText: true), glyph: "\uE8D2");

        AddMenuItem(menu, "Preview", () => EditEntry(entry, rename: false, preview: true), glyph: "\uE890");
        AddMenuItem(menu, "Rename", () => EditEntry(entry, rename: true), glyph: "\uE8AC");
        if (isText)
            AddMenuItem(menu, "Edit text", () => EditEntry(entry, rename: false), glyph: "\uE70F");

        menu.Items.Add(new Separator());
        var pin = new MenuItem
        {
            Header = entry.BoardId is null ? "Pin to board" : "Move to board", Icon = MenuIcon("\uE718"),
        };
        AddPinDestinations(pin, [entry.Id], entry.BoardId);
        menu.Items.Add(pin);

        if (SelectedBoard.Id is { } board)
        {
            if (entry.InHistory)
                AddMenuItem(menu, "Show in History", () => ShowClip(entry.Id, null), glyph: "\uE81C");

            AddMenuItem(menu, "Unpin", () => RunBoardChange(() =>
            {
                current.Unpin(board, [entry.Id]);
                return board;
            }), glyph: "\uE77A");
        }
        else
        {
            if (entry.BoardId is { } pinnedBoard)
                AddMenuItem(menu, "Show on pinboard", () => ShowClip(entry.Id, pinnedBoard), glyph: "\uE718");

            AddMenuItem(menu, "Delete from History", () => Delete(entry.Id), glyph: "\uE74D", destructive: true);
        }

        OpenMenu(card, menu, placement);
    }
}
