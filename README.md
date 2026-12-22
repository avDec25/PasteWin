# PasteWin

PasteWin is a Windows 11 x64 clipboard manager under development. See [features.md](features.md) for the product specification and [plan.md](plan.md) for implementation progress.

## Build and test

From the root of a clean checkout on Windows 11 x64, use the x64 .NET SDK pinned in [global.json](global.json). The current projects have no external NuGet package dependencies.

```powershell
dotnet build PasteWin.sln
dotnet run --project tests/PasteWin.Tests --no-build
```

The test project is a console runner. It exits with a nonzero status on failure and can run without a desktop.

## Run the development build

```powershell
dotnet run --project src/PasteWin.App --no-build
```

Use a Windows test account for interactive checks. The development build captures eligible Unicode text from new clipboard updates and saves it in the current profile under `%LOCALAPPDATA%\PasteWin`. It uses the Windows SQLite library with FTS5 and FTS5 secure-delete support.

Close the window with **X**, choose **Quit** from the notification area, or press **Ctrl+C** in the terminal where you launched PasteWin to stop capture and exit.

PasteWin starts in the notification area. Press and release **Ctrl+Win** to slide the rack up and focus the clip list. Press **Enter** to copy the selection, slide the rack away, and return to the previous window. Press **Esc** to dismiss the rack without copying. Clipboard capture continues while the rack is hidden.

Use **Tab** and **Shift+Tab** to cycle through the board picker, search, buttons, filters, and clip cards. Press **Down** from search to jump to the clips, then use **Left** and **Right** to move between cards. Press **Shift+F10** on a card to open its context menu. Use the arrow keys to move through a menu, **Enter** to choose an action, and **Esc** to close it.

PasteWin opens as a rack just above the taskbar on the display with the pointer. Scroll sideways through clip cards with the mouse wheel or the bottom scrollbar. Use the **•••** menu for clip actions, pinboard management, and optional filters. The rack uses Windows Acrylic and the editors use Mica where supported. PasteWin follows the Windows app theme, contrast, transparency, and animation preferences. Copy synthetic text in another app, search for it in PasteWin, then select the card and press **Enter** to copy it back for manual paste. Use **Ctrl+F** to focus search, **Space** to preview, **F2** to rename, and **Ctrl+E** to edit. Select several rows and choose **Copy** to join their text in display order.

