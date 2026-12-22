# PasteWin development build verification

Tester and date —  
Windows 11 version and OS build (`winver`) —  
SDK version (`dotnet --version`) —  

Enter **Pass**, **Fail**, or **Skipped** under each result. Use **Feedback** for what you observed, including any exact error text or steps that reproduce a problem. Use a Windows test account and synthetic text. Run **Erase history** only against that test account's history.

## Build and launch

1. **Build and run automated checks.** From the project root, run the commands below. Expect a successful build and three `PASS` lines covering capture rules, SQLite history, and pinboards.

   ```powershell
   dotnet build PasteWin.sln
   dotnet run --project tests/PasteWin.Tests --no-build
   ```

   - Result — passed was reported no warnings or errors
   - Feedback — none

2. **Launch without capturing the existing clipboard.** In Notepad, copy `pw-before-launch`, then run `dotnet run --project src/PasteWin.App --no-build`. The panel and tray icon should appear. Search for `pw-before-launch`. It should be absent until you copy it again while PasteWin is running.

   - Result — passed
   - Feedback — same behavior observed

## Capture and search

3. **Capture Unicode and preserve it across restart.** Copy `pw-roundtrip 日本語 café & tea` in Notepad. Expect a row with that text, a source, and a time. Quit from the tray, relaunch, and confirm the same row is still present.

   - Result — passed
   - Feedback — same behavior observed

4. **Count intentional repeats.** In Notepad, copy `pw-repeat` twice in succession with a short pause between copies. Expect one row showing **Copies 2**. Copy the same text from a second app. If PasteWin identifies a different source, expect a separate row showing **Copies 1**. Record the displayed sources.

   - Result — passed
   - Feedback — same behavior observed

5. **Search text and filter results.** With the round-trip row present, use **Ctrl+F** and search for `pw-round`, `本語`, and `&` separately. Each should find that row. Clear the query, enter the row's displayed source in the source field, and set the date to today. The row should remain visible. Change the date to tomorrow or enter an unrelated source to exclude it. Clear both filters afterward.

   - Result — passed
   - Feedback — same behavior observed

6. **Navigate, preview, and change layout.** Resize the panel, toggle **Compact** on and off, and use the arrow keys in the result list. Select the round-trip row and press **Space**. Expect the full original text in a read-only preview. Close it and confirm you can continue navigating.

   - Result — passed 
   - Feedback — same behavior observed

## Copy, edit, and delete

7. **Copy back and check for duplicates.** Select the round-trip row and press **Enter**. Paste in Notepad and compare the result with the original, including Japanese characters and punctuation. Refresh the view by clearing and re-entering the search. The row and copy count should be unchanged. Repeat with a double-click and with **Ctrl+1** when the intended row is first.

   - Result — passed 
   - Feedback — same behavior observed

8. **Join multiple rows in display order.** Copy `pw-join-first` and then `pw-join-second` from Notepad. In PasteWin, select both rows with Ctrl-click, choose **Copy**, and paste into Notepad. Expect both values separated by a newline, in the same order as the visible rows.

   - Result — passed
   - Feedback — same behavior observed. Update: Use the order in which the Ctrl-click selects them to paste


9. **Rename and edit with search updates.** On the round-trip row, press **F2** and save `pw-renamed`. Press **Ctrl+E** and replace the text with `pw-edited Ω`. Search for the new title and new text separately, then search for the old fragment `roundtrip`. Expect the row under both new queries and no match under the old query. Copy the edited row back to Notepad to confirm the exact replacement text.

   - Result — passed
   - Feedback — same behavior observed

10. **Delete one clip.** Select the edited row, choose **Delete**, and search for `pw-renamed` and `pw-edited`. Expect both searches to be empty and an unrelated row to remain.

    - Result — passed
    - Feedback — same behaviour observed

## Tray, pause, and cleanup

11. **Close with X.** Close the panel using **X**. Expect the tray icon to disappear and the launch command to return to the PowerShell prompt. Copy `pw-after-close` in Notepad before relaunching. Expect that value to be absent from history.

    - Result — passed
    - Feedback — same behaviour observed

12. **Pause indefinitely and resume.** Choose **Pause until resumed** and hover over the tray icon to check its status. Copy `pw-paused` and confirm it is absent. Choose **Resume capture** and confirm that `pw-paused` stays absent. Copy `pw-resumed` and confirm it appears.

    - Result —  passed
    - Feedback — same behavior observed

13. **Pause on a timer.** Choose **Pause for 15 minutes**, confirm the tray tooltip shows a resume time, and copy `pw-timed-pause`. After the timer expires, check that the tray pause status clears. Copy `pw-after-timer`. Expect only the latter to appear.

    - Result —
    - Feedback —

14. **Check tray Quit and terminal Ctrl+C.** Choose **Quit** from the tray and confirm the icon disappears and the PowerShell prompt returns. Relaunch, focus the launch terminal, and press **Ctrl+C**. Expect the panel and tray icon to disappear and the prompt to return again.

    - Result — passed
    - Feedback — same behavior observed

15. **Erase test history and verify it stays erased.** In the test account, choose **Erase history** and answer **No**. Confirm an existing row remains. Repeat and answer **Yes**. Clear the filters, confirm the list is empty, then quit and relaunch. Expect the list to remain empty. Copy a new synthetic value and confirm capture still works.

    - Result — passed
    - Feedback — same behavior observed

## Checks for a later build

Single-instance activation, startup registration, global shortcut and conflict handling, app reset, active-display placement, controlled busy-clipboard and malformed-marker tests, and signed MSIX installation still need implementation or a dedicated test setup. Track those in [plan.md](plan.md).

## Phase 4 rich-text checks

The previous development checklist passed according to the tester. Run these additional checks on the Release build. Quit any open PasteWin window before starting:

```powershell
dotnet run --project src/PasteWin.App -c Release --no-build
```

16. **Round-trip formatted text.** Copy a bold phrase from a browser or rich-text editor. Find it in PasteWin, preview it with **Space**, then use **Copy** and paste into a rich-text editor that accepts the source format. Expect readable plain text in the preview and preserved formatting in the destination. Use **Copy as text** and paste again to check the plain-text fallback.

    - Result — passed
    - Feedback — same behavior observed

17. **Confirm plain-text conversion.** Rename a formatted clip and check that **Copy** still preserves its formatting. Edit its text, choose **Save**, then decline the conversion. Verify the prior text and formatting remain. Edit it again and accept conversion. Expect the updated text to paste without the original formatting.

    - Result —
    - Feedback —

18. **Preview a link and swatch.** Copy a standalone URL such as `https://example.com/` and preview it. Expect an **Open link** button. Opening the preview should leave the browser unchanged until you select that button. Preview `#1a2b3c`, then `235442`. Expect a swatch for the first value and ordinary text for the second.

    - Result —
    - Feedback —

## Phase 4 pinboard checks

The rich-text and copy-status checks passed according to the tester. Quit any open PasteWin window before starting the updated build:

```powershell
.\src\PasteWin.App\bin\PinboardVerification\PasteWin.App.exe
```

19. **Create and organize boards.** Use **Board actions** to create two pinboards. Rename one, choose a different color, and move it earlier or later. Quit and reopen. Expect the names, colors, and order to persist.

    - Result —
    - Feedback —

20. **Pin, find, and move a clip.** Copy a synthetic value, select its history row, then choose **Pin to board** and pick the first board. Search for the clip on that board. Select the clip and use **Board actions** to show it in history. Pin it to the second board and confirm that only the second board contains it.

    - Result —
    - Feedback —

21. **Unpin without deleting history.** On the second board, select the clip and choose **Unpin**. Expect the clip to disappear from the pinboard and remain available in History.

    - Result —
    - Feedback —

22. **Erase test history and delete a pinboard.** In the test account, pin one synthetic clip and leave another unpinned. Confirm **Erase history**. Expect History to be empty and the pinned clip to remain searchable and copyable on its board after a restart. Delete that board and confirm it and the clip no longer appear.

    - Result —
    - Feedback —

## Bottom rack checks

Quit any open PasteWin window, then start the rack build from the project folder:

```powershell
.\src\PasteWin.App\bin\RackVerification\PasteWin.App.exe
```

23. **Open and restore the rack.** Expect a brief slide-up into view above the taskbar. If Windows animations are turned off, expect the rack to appear immediately. Minimize the rack and use **Open PasteWin** from the tray to bring it back. If you have a second display, open the rack with the pointer on that display and check that it fits its working area.

    - Result —
    - Feedback —

24. **Browse and copy cards.** With enough clips to fill the rack, scroll sideways with the wheel or bottom scrollbar. Use the arrow keys to move between cards. Search for a known clip, press **Enter**, and verify the status identifies the copied card.

    - Result —
    - Feedback —

25. **Use secondary actions.** Open **•••** and verify that filters, compact cards, clip editing, and pinboard actions are accessible. Show and hide filters and check that the rack stays anchored while the cards remain usable.

    - Result —
    - Feedback —

## Fluent appearance checks

Quit any open PasteWin window, then launch:

```powershell
.\src\PasteWin.App\bin\FluentVerification\PasteWin.App.exe
```

26. **Check Windows materials.** With Transparency effects enabled, open the rack over a background with visible detail. Expect background Acrylic around the solid clip cards. Open a clip editor or pinboard editor to see its Mica foundation. Compare the active and inactive appearances.

    - Result —
    - Feedback —

27. **Check appearance preferences.** Try Windows light and dark app modes, then turn Transparency effects off. Expect readable colors in both modes and a solid rack when transparency is disabled. If available, try a Windows contrast theme and confirm labels and keyboard focus remain visible.

    - Result —
    - Feedback —

28. **Check keyboard and reduced motion.** Tab through the toolbar, use the arrow keys in the rack, and press **Esc** to minimize. Restore from the tray. With Windows Animation effects disabled, expect the rack to appear without sliding.

    - Result —
    - Feedback —

## Acrylic and scroll refinement

Quit any open copy of PasteWin before testing this build:

```powershell
.\src\PasteWin.App\bin\AcrylicScrollVerification\PasteWin.App.exe
```

29. **Check Acrylic with an active rack.** Turn on Windows Transparency effects and open the rack over a colorful background. Expect the background colors to show through as blurred Acrylic, including beneath the tinted cards. Turn Transparency effects off and check that the rack and cards become solid.

    - Result —
    - Feedback —

30. **Check continuous scrolling.** Populate the rack with enough clips to overflow. Scroll sideways with the wheel and, if available, a precision touchpad. Check short scrolls, rapid repeated scrolls, reversal, and both ends of the rack. Drag the scrollbar to check that it follows the pointer. With Windows Animation effects turned off, expect immediate wheel scrolling.

    - Result —
    - Feedback —

## Image cards and application headers

Quit earlier PasteWin builds before starting the build that upgrades the history database:

```powershell
.\src\PasteWin.App\bin\ImageTileVerification\PasteWin.App.exe
```

31. **Capture and reuse an image.** Copy an image from Paint or use Snipping Tool. Look for an **Image** card with a thumbnail and pixel dimensions. Press **Space** to open the larger preview, then use **Copy** and paste into Paint. Quit and reopen PasteWin to check that the thumbnail survives.

    - Result —
    - Feedback —

32. **Compare application headers.** Copy content from two desktop apps with distinct executable icons. Check for the source app icon and a header matching the dominant visible color of that icon. The app name and clip type should remain legible. If an icon is unavailable, expect a neutral header. Existing rows can gain the source icon after the next capture attributed to that source.

    - Result —
    - Feedback —

## Image capture and application attribution follow-up

33. **Copy from Paint and Snipping Tool.** Quit the previous PasteWin instance and launch the updated Release build from the project folder.

    ```powershell
    dotnet run --project src/PasteWin.App -c Release --no-build
    ```

    Copy a small Paint selection, then make a Snipping Tool capture. Each should produce an image card when its clipboard formats are supported. Press **Space** to verify the full preview. Record the source label and whether Windows attributed it as confirmed, **Likely**, or **Unknown**. Repeat with text copied from Notepad to check that ordinary capture still works.

    - Result —
    - Feedback —

## Copying image files from File Explorer

34. **Capture and reuse a local file reference.** Quit the previous PasteWin instance and launch the current Release build. In File Explorer, select a small PNG or JPEG on your local disk and press **Ctrl+C**. Expect a **File reference** card with the filename. Search by filename, select the card, choose **Copy**, and paste into a different test folder. Expect Explorer to copy the file and leave the original in place.

    - Result —
    - Feedback —

35. **Verify cut and missing-file handling.** On a synthetic test file, press **Ctrl+X** in Explorer and confirm it creates no file reference. Copy the test file, move or rename it, then select its original reference in PasteWin and choose **Copy**. Expect an unavailable-file message.

    - Result —
    - Feedback —

36. **Preview a referenced image.** Copy a local PNG or JPEG in Explorer. The **File reference** card should show the thumbnail and a link icon immediately to the left of the application icon in the header. Press **Space** and check that the larger preview shows the image without an overlay. Copy the card and paste into a test Explorer folder to verify it is still a file copy. A direct pixel copy from Paint should show an **Image** card without the link badge.

    - Result —
    - Feedback —

37. **Open clip actions from the card.** Right-click a text clip, an image, and a file reference. Check that the menu targets the clicked card and offers editing only for text. On a pinboard, check that the menu offers **Unpin**. With a card focused, open the same menu with **Shift+F10**.

    - Result —
    - Feedback —

38. **Check the taskbar-style rack.** The rack should sit just above the taskbar, with a small gap. In light and dark Windows modes, check that the pill-shaped **Search** field stays legible with and without text. Right-click a clip, open the pinboard submenu with the mouse and the arrow keys, and check the rounded surfaces, icons, and visible focus.

    - Result —
    - Feedback —

39. **Check menu motion and pointers.** Right-click a card and open its pinboard submenu. Both should slide and fade in. Turn off Windows Animation effects and confirm that both open immediately. Hover over a card, toolbar button, dropdown, menu item, and scrollbar to check for a hand cursor. The search and edit fields should retain the text cursor.

    - Result —
    - Feedback —
