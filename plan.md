# Windows 11 clipboard manager implementation plan

[features.md](features.md) defines the product behavior, proposed defaults, and release checks. This plan assumes a new C# and WPF application. Each phase ends with a working build and repeatable checks. Phases 1–4 are in progress.

## Milestones and dependencies

| Milestone | Phases | What a user can do |
| --- | --- | --- |
| Internal text MVP | 1–3 | Install offline, capture text with privacy controls, search history, and copy an entry back |
| Everyday use | 4–5 | Organize and edit clips, reuse images and files, and paste a sequence into another app |
| Feature complete | 6–8 | Search screenshots, protect private clips, and restore or transfer a library |
| Release candidate | 9 | Install or upgrade on a clean Windows 11 x64 PC and pass the release checklist |

Build phases 1–4 in order. Queue work and OCR can proceed independently after phase 4. Integrate both before testing locked boards, since both can retain copies of sensitive data. Finalize backup and transfer after the locked storage format is stable.

## Proposed solution structure

| Project | Responsibility | First needed |
| --- | --- | --- |
| `src/PasteWin.App` | Compose services, own the WPF message loop, tray, panel, and settings | Phase 1 |
| `src/PasteWin.Core` | Define clip types, capture rules, lifecycle transitions, and interfaces for platform services | Phase 1 |
| `src/PasteWin.Windows` | Wrap clipboard, hotkeys, window focus, input, OCR, verification, and DPAPI | Phase 1 |
| `src/PasteWin.Storage` | Own SQLite connections, migrations, indexing, retention, and snapshots | Phase 2 |
| `tests/PasteWin.Tests` | Exercise rules with fake services and storage with temporary databases | Phase 1 |
| `tests/PasteWin.WindowsHarness` | Act as a controlled clipboard source and paste destination in an interactive Windows session | Phase 1 |

Keep Core independent of WPF, Win32, and SQLite. Let the Windows and Storage projects implement interfaces defined in Core. Add each interface with its first use. The UI receives results and progress updates without waiting synchronously for clipboard retries, disk writes, or OCR.

## Phase 1 — Windows shell and offline deployment

Complete these tasks in order so the first build can be tested before it stores clipboard contents.

- [x] Create the solution and Phase 1 projects. Pin a supported .NET LTS SDK and document clean checkout, build, and test commands. Add a test that exercises a launch or shutdown decision without a desktop.
- [ ] Run one standard-user instance per interactive session. Route a second launch to the existing panel. Add tray commands, opt-in startup, and shutdown from the window, tray, and launch terminal.
- [ ] Add a hidden message window and register the clipboard listener. For this phase, count notifications without reading payloads. Unregister on quit. Add configurable `Ctrl+Alt+V`, retain tray access on conflicts, and leave `Win+V` alone.
- [ ] Build the Windows harness. Give it controls to publish synthetic formats, hold and release the clipboard, and record paste requests. Keep test data out of the user's regular profile by running interactive checks in a test account.
- [ ] Target x64 only. Publish the app for `win-x64` with x64 native dependencies and produce a signed, self-contained x64 MSIX. Document certificate trust and offline dependencies. Keep signing credentials outside the repository. Verify package identity, native SQLite with FTS5, OCR availability, and the desktop verification dialog in the packaged app.

**Progress.** The x64 Debug build passed with .NET SDK 8.0.428. Window close and tray Quit now exit, and the console-enabled development executable handles Ctrl+C. The user reported that all checks in the development verification checklist passed. The next Phase 1 work is per-session activation and opt-in startup.

**Exit check.** Install offline on Windows 11 x64. Launch twice, minimize and reopen the panel, force a shortcut conflict, and verify that window close and tray Quit exit. Confirm there is one listener per session and that quit releases its registrations. Record how missing OCR and unavailable user verification are reported.

## Phase 2 — Privacy controls and durable text capture

- Connect the listener to a dedicated clipboard thread. Apply owner-based exclusions, unknown-source preferences, privacy markers, and app-write suppression before reading text. Bound retries and snapshot sizes. Release the clipboard before processing or writing to disk.
- Implement timed and indefinite pause with tray status. Invalidate retries and pending writes on pause. Start from the next update on launch or resume. Keep content and paths out of diagnostics.
- Create a versioned SQLite library in the package's local cache. Separate payloads, occurrences, board memberships, and settings. Give clips stable IDs and revisions. Serialize writes and coordinate maintenance across sessions sharing the library.
- Distinguish duplicate notifications from intentional recopies. Compare the final nonzero sequence number after reading while the clipboard is still open. Coalesce consecutive copies only when the known source and every stored representation match. Emit one event per accepted copy after commit, even when only the repeat count changed.
- Enforce the 1 MiB text limit, 30-day retention, and configurable 1 GiB payload budget. Implement transactional pruning, low-space handling, secure deletion, and WAL maintenance. Use an injectable clock and small test quotas.

**Progress.** A hidden Windows listener queues text capture off the UI thread. Tray controls support timed and indefinite pause, and a versioned SQLite library persists accepted text with a 30-day retention window and fixed 1 GiB budget. Desktop-independent tests pass for privacy rules, repeat handling, rollback, and reopening. Persistent capture settings, packaged storage, low-space and concurrency checks, and the interactive exit check are open.

**First end-to-end test.** Publish the same text twice from one known source and replay a duplicate notification for the second write. Expect one history occurrence, a repeat count of two, and two accepted-copy events. Repeat from a second source and expect a second occurrence. In Phase 5, assert that the queue contains all three copies in order.

**Exit check.** Use synthetic copies to test rapid replacement, delayed rendering, a busy clipboard, malformed flags, unknown owners, and pause during a retry or write. Inspect the database after restart. Excluded content must be absent, intentional repeats must follow the source rules, and failed writes must leave existing data intact.

## Phase 3 — Searchable history and clipboard replay

- Build the resizable panel with compact mode, active-display placement, virtualized results, source and time, previews, keyboard navigation, numbered shortcuts, rename, text editing, and deletion.
- Index ordinary titles and text transactionally with FTS5. Add literal prefix and bounded substring search, app/type/date filters, and navigation back to an occurrence. Configure secure deletion on each index.
- Implement one clipboard writer for all reuse actions. Validate formats before clearing the clipboard, write privacy and per-write markers first, and handle busy or partial writes. Default Enter and double-click to copying the selection. Support plain-text reuse and joining selected text in display order.
- Add confirmed history erasure and app reset. Route all deletion through shared cleanup so later phases can invalidate previews, queue entries, and OCR jobs.
- Add a settings view for startup, shortcuts, capture exclusions, unknown sources, retention, and storage budget. Show why capture stopped and how to resume it. Verify settings survive restart and reset returns them to the defaults in [features.md](features.md).

**Progress.** The x64 Debug build and desktop-independent tests pass on .NET SDK 8.0.428. The panel reads persisted history and supports FTS5 prefix search, bounded literal fragments, source/date filtering, compact rows, preview, copy and join, editing, deletion, and confirmed history erasure. Text replay writes the Windows exclusion flag and per-write marker before the payload. The user reported that all checks in the development verification checklist passed, including Unicode replay. The panel now opens as a bottom rack with an animated entrance, horizontal clip cards, and placement on the display with the pointer. Interactive rack checks, settings, app reset, and controlled marker-failure verification are open. The development build uses the Windows SQLite library. Packaged FTS5 deployment remains part of Phase 1 verification.

**Exit check.** Copy Unicode and CJK samples, restart, search by fragments and punctuation, edit an entry, and paste it manually into another app. Verify old search terms disappear, replay creates no extra occurrence, and a failed marker write never publishes unmarked text. Demonstrate the internal text MVP.

## Phase 4 — Rich content, editing, and personal pinboards

- Add HTML and RTF with complete plain-text fallback, inert previews, and explicit conversion when edits would lose formatting. Recognize links and color swatches without fetching resources. Open links only on user request.
- Normalize supported PNG and DIB variants, enforce encoded and decoded limits before allocation, and support rotation, preview, and compatible bitmap replay. Increment revisions on edits.
- Store local Explorer file references without reading file contents. Reject cut operations. Recheck locality and availability before reuse, offer verified subsets or manual replacement, and publish copy-only preferences. Support combined file lists and compatible drag and drop.
- Add board creation, ordering, colors, membership changes, filters, and context navigation. Keep pins through expiry and history erasure. Extend search to URLs and filenames. Respect the shared budget when pins occupy all available space.

**Progress.** The x64 Release build and automated tests passed with .NET SDK 8.0.428. The Windows clipboard reader retains bounded HTML and RTF alongside Unicode text. History stores these formats in schema version 2 and compares them when coalescing repeats. Single-item Copy preserves available formats, Copy as text uses the Unicode fallback, and changing formatted text requires conversion confirmation. Preview displays plain text and recognizes standalone HTTP(S) links and color swatches. The user reported that the rich-text and copy-status verification passed. Schema version 3 adds one pinboard membership per clip, with board creation, rename, color, order, move, unpin, and deletion. Board filtering and context navigation are wired in the panel. Automated checks passed for expiry, history erasure, orphan cleanup, and the shared payload budget. The image workflow now captures PNG and supported DIB variants, stores bounded PNG thumbnails, shows image dimensions, and replays PNG with a DIB fallback. Cards show local source application icons with dominant-color headers when available. Automated storage checks and a Windows codec and render check passed. Interactive image round-trips, rotation, remaining bitmap variants, drag and drop, and file-reference replacement and subset selection remain open. Explorer copies on local fixed drives now appear as filename-searchable file references, with copy-only replay after locality and availability checks. Automated storage and native Unicode file-drop format checks passed. The interactive Explorer round-trip remains open.

**Exit check.** Round-trip samples through a browser, a rich-text editor, an image editor, and Explorer. Test oversized data, stale rich formats, mixed file lists, mapped drives, remote placeholders, and missing originals. Verify pinned clips survive expiry and history erasure, then verify orphan cleanup after board deletion.

## Phase 5 — Direct paste and sequential pasting

- Add optional direct paste. Track the intended window and process, restore focus, wait for released modifiers, and recheck the clipboard marker and sequence immediately before sending input. Fall back to manual paste if the destination is uncertain.
- Build the in-memory queue from selected items or accepted capture events. Implement reorder, reverse, remove, undo, out-of-order paste, and combined text with an incompatible-item warning. Enforce 100 entries and 128 MiB including undo.
- Register configurable Paste Next. Distinguish staged, shortcut sent, and manual advance. Advance only on a full input event count or explicit user action. Never retry partial sends automatically. Invalidate queue data on close and erase as specified.

**Exit check.** Queue repeated values, prune history, and paste in order. Change focus, replace the clipboard, simulate partial input, and try an elevated target. Verify no unintended advancement, no automatic resend, and no claim that the destination accepted the text. Fill the queue and confirm ordinary capture continues.

## Phase 6 — On-device OCR

- Select an installed Windows recognizer and support disabling OCR. Scale a working image to engine limits, map word rectangles back to original coordinates, and add highlights, searchable text, and Copy image text.
- Run one job at a time with up to 20 pending IDs, newest first. Expose deferred status and retry. Check library identity, clip revision, and board protection inside the write transaction before accepting results.

**Exit check.** Search a resized screenshot and verify highlights after rotation. Exceed the pending limit, retry a deferred job, and delete an image during recognition. Verify stale results disappear and normal image paste works offline without a recognizer.

## Phase 7 — Locked boards and sensitive clipboard handling

- Gate access with Windows user verification. Keep boards locked on failure or cancellation. Relock manually, after three minutes away, on session lock, and on suspend. Drop decrypted views and invalidate pending unlock requests on relock.
- Encrypt payloads and private labels with user-scoped DPAPI. Implement distinct copy, move, whole-board lock, and verified unlock flows. For moves, remove ordinary references and search data transactionally, evict previews and queue/undo copies, and reject late OCR results.
- Offer 60-second clipboard clearing. Check the exact write marker and nonzero sequence while holding the clipboard open. Explain the limits of same-user protection and clipboard clearing.

**Exit check.** Compare copy and move using a unique test string. Inspect ordinary records, search results, previews, queue, and undo after a move. Force encryption failure and verify rollback. Test cancellation, suspend, delayed OCR, and a newer clipboard write just before clearing.

## Phase 8 — Local backup, restore, and transfer

- Use SQLite's Backup API and validate a completed snapshot before replacing a backup. Reject known remote and synced destinations. Explain ordinary plaintext exposure and profile requirements for locked data.
- Require exclusive library access for restore. Stage and validate schema, integrity, foreign keys, and locked-record readability. Keep database generations and their WAL files separate. Preserve the previous library until reopen succeeds and recover interrupted switches on startup.
- Version portable exports and exclude locked records. Validate all imported formats, limits, paths, and available space. Preview conflicts, import atomically without evicting existing records, and rebuild derived data.

**Exit check.** Restore a snapshot containing committed WAL changes. Simulate corrupt input, a different DPAPI profile, interrupted replacement, and failed reopen. Confirm rollback and prior capture state. Transfer ordinary clips to a second account and verify locked content is absent and oversized imports leave the library unchanged.

## Phase 9 — Release qualification

- Run every [verification check in the specification](features.md#verification-before-release) on supported Windows 11 x64 builds. Include clean install, local package upgrade, migration from the preceding schema, restart, and reset. Use test profiles for destructive checks.
- Exercise multi-monitor scaling, keyboard-only operation, hotkey conflicts, session switching, high-volume capture, and constrained disk space. Record panel opening time, search latency, and peak memory with a representative full library.
- Monitor app processes for outbound connections during offline workflows and repeat with networking available to detect attempted calls. Check previews, OCR, install, and local upgrades. Document Windows clipboard sync, remote redirection, backup, and uninstall precautions.
- Publish the signed x64 package, offline dependencies, installation and recovery guide, and a test report listing OS build, architecture, package version, results, and unresolved issues.

**Release gate.** Require all release checks to pass on Windows 11 x64. Block release on privacy leaks, data loss, unintended paste, app-initiated network traffic, or failed recovery. Record any untested scenario explicitly.

## Regression checks across phases

Run each row when its last dependency lands and again for release. Use temporary databases for storage checks and the packaged app for checks involving Windows focus, identity, or session state.

| Scenario | Introduced in phases | Expected result |
| --- | --- | --- |
| Pause before a pending capture commits, then resume | 2, 5 | Neither history nor the queue receives the stale copy. The next eligible copy reaches both. |
| Expire an unpinned occurrence, then erase history | 2, 3, 4, 5 | Expiry preserves a queued snapshot. Explicit erasure clears queue and undo while retaining pinned items. |
| Change a file path to a remote location after queueing | 4, 5 | Replay revalidates the path and withholds the unverified reference. |
| Move a queued image into a locked board during OCR | 4, 5, 6, 7 | Queue and undo lose the snapshot. Late OCR cannot recreate a searchable result. |
| Relock while verification is pending | 7 | A late success cannot reopen the board after session lock or suspend. |
| Restore a library containing the same clip IDs as the old one | 2, 5, 6, 8 | Old previews, queue items, and delayed OCR results cannot enter the replacement library. |
| Restore while a second session is writing | 2, 8 | Restore obtains exclusive access or stops before replacing any files. Both sessions retain a usable library. |

For each phase, record the build identifier, automated test result, Windows checks performed, and outstanding failures. Keep synthetic fixtures and regression tests alongside the implementation. Mark a phase complete only after its exit check passes.

