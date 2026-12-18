# Vanta feature inventory (made from the code, before any UI change)

Every page, with every control, setting, shortcut and popup the code builds. Your checklist (FEATURE CHECKLIST.md) is covered; this adds what the screenshots missed.

- **Old place**: where it is in Vanta 0.10.x. **New place**: where the target puts it (a control the target doesn't show stays on its page, restyled, at most 2 clicks away, and in search).
- **Code**: the handler or method it calls today (unchanged by the redesign). "(built in code)" means the page creates it in C#; the label is how to find it.
- **Tested**: filled in when that tab is redone. Nothing has been tested against the new design yet, so every row says *not yet*.

## Window (sidebar, top bar, search, tray)

**Old place:** Every screen  
**New place:** Slim icon-only glass sidebar (Home, Games, Clips, PC, Gear, then Search and Settings). Logo menu: version, update check, language, Vanta's own CPU/GPU/RAM. Window buttons stay top right.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Search (Ctrl+K) | button | `SearchButton_Click` | not yet |
| Settings | button | `Settings_Click` | not yet |
| Home | choice | `Nav_Click` | not yet |
| Games | choice | `Nav_Click` | not yet |
| VALORANT | choice | `Nav_Click` | not yet |
| Roblox | choice | `Nav_Click` | not yet |
| Path of Exile 2 | choice | `Nav_Click` | not yet |
| Clips | choice | `Nav_Click` | not yet |
| Diagnose | choice | `Nav_Click` | not yet |
| Health | choice | `Nav_Click` | not yet |
| Weekly report | choice | `Nav_Click` | not yet |
| Tweaks | choice | `Nav_Click` | not yet |
| Input lag | choice | `Nav_Click` | not yet |
| GPU tuning | choice | `Nav_Click` | not yet |
| Measure | choice | `Nav_Click` | not yet |
| Speed test | choice | `Nav_Click` | not yet |
| Debloat | choice | `Nav_Click` | not yet |
| Clean slate | choice | `Nav_Click` | not yet |
| Startup apps | choice | `Nav_Click` | not yet |
| Keep it fresh | choice | `Nav_Click` | not yet |
| Security | choice | `Nav_Click` | not yet |
| Undo &amp; restore | choice | `Nav_Click` | not yet |
| PC guide | choice | `Nav_Click` | not yet |
| Mouse | choice | `Nav_Click` | not yet |
| Keyboard | choice | `Nav_Click` | not yet |
| Controller | choice | `Nav_Click` | not yet |
| Crosshair | choice | `Nav_Click` | not yet |
| Reaction trainer | choice | `Nav_Click` | not yet |
| Macros | choice | `Nav_Click` | not yet |
| Settings | choice | `Nav_Click` | not yet |
| Language | button | `Lang_Click` | not yet |
| &#xE921; | button | `Min_Click` | not yet |
| &#xE922; | button | `Max_Click` | not yet |
| &#xE8BB; | button | `Close_Click` | not yet |
| Install now | button | `Update_Click` | not yet |
| Later | button | `UpdateLater_Click` | not yet |
| Cancel | button | `UpdateCancel_Click` | not yet |
| Skip this version | button | `UpdateSkip_Click` | not yet |
| NoticeBtn | button | `Notice_Click` | not yet |
| NoticeSkipBtn | button | `NoticeSkip_Click` | not yet |
| Stop after this item | button | `DialogStepStop_Click` | not yet |
| Continue | button | `DialogOk_Click` | not yet |
| Ctrl+K | shortcut | `(built in code, MainWindow.Shell.cs)` | not yet |
| Ctrl+1 | shortcut | `(built in code, MainWindow.Shell.cs)` | not yet |
| Ctrl+6 | shortcut | `(built in code, MainWindow.Shell.cs)` | not yet |
| Esc | shortcut | `(built in code, MainWindow.Shell.cs)` | not yet |
| Skip setup | button | `(built in code, SetupWizard.cs)` | not yet |
| Back | button | `(built in code, SetupWizard.cs)` | not yet |
| That's not me | button | `(built in code, SetupWizard.cs)` | not yet |
| Start with Windows | control (Option) | `(built in code, SetupWizard.cs)` | not yet |
| Open without the admin prompt | control (Option) | `(built in code, SetupWizard.cs)` | not yet |
| Desktop shortcut | control (Option) | `(built in code, SetupWizard.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.MainWindow, Vanta, True, Tabular, Display, False, Root, Backdrop, AuraA, Fill, Linear, AuraB, Right, Top, Vertical, Horizontal, Center, SearchButton_Click, Settings_Click, Collapsed, Search, Ctrl K, Disabled, Auto, Stretch, NavHighlightT, Left, HOME, Nav_Checked, Nav_Click, GAMES, CLIPS, M4 6 H20 V18 H4 Z M10 9.5 L15 12 L10 14.5 Z, M3 12 H7 L9.5 6 L13.5 18 L16 12 H21, M13 3 L6 13 H11.5 L10.5 21 L18 11 H12.5 Z, M5 5 H19 V19 H5 Z M8.5 12 L11 14.5 L15.5 9.5, M12 3 V11 M7.2 6.2 A7.5 7.5 0 1 0 16.8 6.2, M19.5 12 A7.5 7.5 0 1 1 17.1 6.5 M18 3 V7 H14, GEAR, M13 3 L5 13.5 H11.5 L10.5 21 L19 10.5 H12.5 Z, SETTINGS, Bottom, Transparent, Hand, Logo_Hover, Logo_Down, Logo_Click, LogoShineT, Bold, WordMarkT, Check for updates, Version_Click, VersionChip_Hover, TabLineT, Dock, DockHoverT, DockHighlightT, GameModePill_Click, Game mode, ClipsPill_Click, Recording, MiniStats_Click, Vanta uses, CPU, GPU, RAM, Lang_Click, Fade, Min_Click, Max_Click, Close_Click, SubLineT, Stage, PageHostT, ToastT, Black, Wrap, Update_Click, UpdateLater_Click, UpdateCancel_Click, UpdateSkip_Click, Notice_Click, NoticeLater_Click, NoticeSkip_Click, Overlay, DialogStepStop_Click, DialogCancel_Click, DialogOk_Click, OK, Done, Couldn't open that, Match Windows, Restart Vanta to switch language?, Restart now, Vanta is still clipping, Your macros are still on, Vanta is in game mode, Game mode on, Your screen, Open the NVIDIA app, Get the NVIDIA app, Skip this driver, Your weekly report is ready, Open the report, Try again, Gear, Sections, Overview, Boost, Test, Clean up, Protect, Guides, Devices, Aim, Groups, Your library and per-game boosts, An overlay crosshair for any game, FPS unlock and graphics fixes, Build guide and in-game planner, Tracker and store, Find what's holding your PC back, Documented, undoable Windows settings, Test whether a change really helps, Ping, jitter and download speed, How your games ran this week, Graphics card settings that matter, Remove apps and clutter you don't use, What opens when Windows starts, Keep only the apps you choose, remove the rest, Find and fix what adds input delay, Keep the PC as fast as after setup, Keys and buttons that do more, Train your reaction and peeks, Track your KovaaK's and Aim Lab progress, DPI, polling rate and feel, Faster key repeat (FilterKeys), PlayStation controllers as Xbox controllers, What your hardware can run, Malware scan and startup check, Every change Vanta made, undoable, Language, updates and how Vanta opens, M12 5 A7 7 0 1 1 11.99 5, Vanta: Clips is on, Vanta tray, Save clip, Open Vanta, Quit Vanta, Opening Vanta, Your games, Check your PC, You, Welcome to Vanta, Let's go, Choose how Vanta opens, Pick your games, Apply the safe tweaks, Tell Vanta who you are, How do you want Vanta to open?, Which games do you play?, Next, Hide other games, Skip this step, Run the check, Problem found, Worth checking, Tweaks applied, Recommended tweaks, Apply the recommended tweaks, Brawlhalla, Name or Brawlhalla ID, Find me, You're set, Finish, Fix what the check found, Your game settings

## Shortcuts, tray and things that work outside the window

**Old place / new place:** unchanged. The redesign changes no shortcut and no background feature. Each stays listed in Settings and in search.

| Shortcut or item | What it does | Code | Tested |
|---|---|---|---|
| Alt+F8 | Save the last moments as a clip | `ClipsService` (ClipSettings.HotkeyKey) | not yet |
| Alt+F6 | Quick clip | `ClipsService` (ClipSettings.QuickKey) | not yet |
| Alt+F7 | Screenshot | `ClipsService` (ClipSettings.ScreenshotKey) | not yet |
| Alt+F9 | Session recording | `ClipsService` (ClipSettings.SessionKey) | not yet |
| Alt+F11 | Clip and copy a share link | `QuickLink`, `ClipToast` (ClipSettings.LinkKey) | not yet |
| Alt+F12 | Bookmark a moment | `ClipsService` (ClipSettings.BookmarkKey) | not yet |
| Ctrl+Shift+O | Show or hide the performance overlay | `GameBoost` / overlay | not yet |
| Ctrl+Shift+X | Show or hide the crosshair | `CrosshairService` | not yet |
| Ctrl+Shift+C | Next saved crosshair | `CrosshairService` | not yet |
| Ctrl+Shift+B | Brawlhalla opponent lookup | `BrawlhallaQuick` | not yet |
| Esc | Stops a running macro; closes popups and the clip editor | `MacroService`, dialogs | not yet |
| Ctrl+K | Search every page | `MainWindow.OpenSearch` | not yet |
| Ctrl+1 … Ctrl+5 | Jump to Home, Games, Clips, PC, Gear | `MainWindow.OnShellKey` | not yet |
| Mouse back button | Previous page | `MainWindow.GoBack` | not yet |
| Tray: Save clip, Open Vanta, Start with Windows, Quit Vanta | Tray menu | `TrayIcon` | not yet |
| Game mode pill, Recording pill | Shown while a game runs / while recording | `MainWindow.SetGameMode`, `ShowClipsPill` | not yet |
| In-game: performance overlay, crosshair, input overlay, PoE2 guide, VALORANT companion, lobby overlay, clip toasts | Outside the window | their services | not yet |

## Your checklist, item by item (Home first; the rest are filled in as each tab is done)

| Item | Old place | New place | Code |
|---|---|---|---|
| Last played game, time played | Home hero | Home: the game's world, "Last played … · 27 min" over the huge title | `PlayLog` sessions |
| Session view | Home "View session" | Home: glass second button | navigates to Weekly report |
| FPS and 1% low | Home hero + tiles | Home: the big number on the right ("147 fps average · 1% low 71") and the line across the art | `PlaySession.AvgFps/Low1/FrameTimeline` |
| Missing-FPS message | Home hero | Home: where the number would be: recent sessions + "Fix FPS reading" | `PlaySession.HasFps` |
| Played today, sessions | Home tiles | Home status line ("Played this week …"); today's time in the line's tooltip and in Weekly report | `PlayLog` |
| Clips saved, recent clips, See all | Home | Home: Recent clips row; the clip count and "See all" on its heading | `ClipLibrary.List` |
| Your week | Home card | Home status line + Weekly report (1 click) | `PlayLog` |
| PC right now | Home card | Home status line: Processor, Graphics, Memory | `LiveStats` |
| Lag check status, Open Input lag | Home card | Home status line: "Your PC is ready" or "N things to fix" (click opens Input lag) | `LagCheck.Run` |
| Quick tools: Clean slate, Input lag, Startup apps, Speed test | Home card | PC screen (its groups row), and search; Input lag also from the status line | navigation |
| Search, settings | Sidebar and top bar (twice) | Sidebar only | `OpenSearch`, `Navigate("settings")` |
| Language, version, Vanta's own CPU/GPU/RAM | Top bar | Logo menu (one click) | `Lang_Click`, `Version_Click`, `UpdateMini` |
| Minimize, maximize, close, tray | Top right | Top right (unchanged) | `Min_Click`, `Max_Click`, `Close_Click`, `TrayIcon` |
| **Games** | | | |
| Game mode, Boost while I play, Performance overlay (Ctrl+Shift+O) | Games ▸ While you play cards | Games: switches along the bottom (same settings); full cards with corner and options in All games ▸ While you play | `Session_Click` via `BarSwitch` |
| Boost's hitch comparison | Boost card | All games ▸ While you play (and the switch's tooltip points there) | `ShowBoostResult` |
| Overlay corner and options | Overlay card | "Overlay options" on the bottom line (when on) → All games ▸ While you play | `BuildOverlayOptions` |
| Lag check, Server ping, Stutter detective | Games ▸ When something feels off | "Lag check, ping and stutters" on the bottom line → All games, same cards | `Net_Click`, `Ping_Click`, `Stutter_Click` |
| Your games with status and checklist count | Tiles | Full-height panels: closed shows "N of M ready", open shows "N of M steps done", first 6 checks tickable | `SliceGames`, `LatencyPlan.SaveTicks` |
| A page per game | Tile → game view | Finish setup / Open checklist → single game page (the panel full window, every check, stats, Play, game page, Weekly report); steps in detail, pro settings, delay check, Remove below | `Open`, `BuildDetailHero` |
| Add a game, 35+ more games, Find something new and filters | Games page | All games panel (last, narrow) → same sections | `OpenPicker`, `OtherToggle_Click`, `ShowSuggestions` |
| VALORANT, Roblox, Path of Exile 2 pages | Tabs over Games | Their panel's "… page" button, All games ▸ Game pages, search | `Navigate("valorant"/"roblox"/"poe2")` |
| **Clips** | | | |
| Recording status, Alt+F8, search, sort Newest / Oldest / Largest, Select, Open folder | Library | All clips (shelf's last tile or Esc), unchanged | `UpdateStatus`, `ApplyLibraryFilter` |
| All, Favorites, Not saved, Saved, Auto clips, Match recaps, filter by game | Library sidebar | All clips ▸ its sidebar (now floating inside the page edges) | `BuildNav` |
| Copy link, Save, favorite, Clip settings, Import, change folder, storage limit | Library | All clips, unchanged | `Link_Card`, `Import_Click`, `Folder_Click` |
| Editor: rename | Title box | The clip's huge name: click it to type (and "…" ▸ Name this clip) | `RenameBox_*`, `Rename_Click` |
| Editor: play, fullscreen, trim | Player | Big glass play while paused, play button under the strip, Space; full screen top right (F); trim strip under the name | `TogglePlay`, `Full_Click`, `Timeline` |
| Editor: input overlay (Off / Keyboard and mouse / Xbox), audio options | Player controls | The quiet line under the trim strip, unchanged (overlays untouched, as asked) | `InputChips`, `AudioBtn_Click` |
| Editor: favorite, rename icon, folder, delete, help | Icon row | "…" menu (one click), with the key list written out | `Fav_Click`, `Reveal_Click`, `Delete_Click` |
| Editor: Save, Share link | Button row | The two big buttons beside the name | `Save_Click`, `Link_Click` |
| Editor: Save a copy, Copy file, Discord copy under 10 MB, More ways to save, compression note | Button row | "…" menu | `Trim_Click`, `CopyFile_Click`, `Discord_Click`, `ExportMore_Click` |
| Switch clips | Close, pick another | Shelf of your 6 newest clips under the strip | `ShowShelf` |
| **PC** | | | |
| Diagnose: run checkup, result, PC specs, next steps | Diagnose page | PC screen: "Run checkup" button (top line) → Diagnose, unchanged; also PC ▸ Overview | `Navigate("diagnose")` |
| Health: CPU, GPU, memory, storage readings, top apps, Copy specs | Health page | PC screen rows (live load, temperature, memory, drive) and each row opened lists the programs using the most; full Health page via the rows' link and PC ▸ Overview | `PcPage`, `TopTasks`, `MonitorPage` |
| Input lag status | Home card | PC screen top line ("N things to fix", Show the steps) and Input lag page with one large verdict, causes ranked | `LagCheck.Run`, `LagPage` |
| Tweaks: apply recommended, 9 filters, search, details, evidence, undo | Tweaks page | Same page; large sentence "N safe tweaks ready", rows without boxes | `TweaksPage` |
| GPU tuning: 8 live readings, graph, risk notice, accept, tuning, reset | GPU page | Same page; the card's name huge, readings bigger, risk notice and lock kept | `GpuPage` |
| Speed test: every number, verdict, fixes | Speed test page | Same page; the gaming verdict is the page's large sentence | `SpeedTestPage` |
| Debloat: breakdown, scan, free space, goal, quick clean | Debloat page | Same page; "X ready to free" as one large number | `DeclutterPage` |
| Startup apps, Keep it fresh, Clean slate, Measure, Undo & restore, Guides | Their pages | Same pages, boxes turned into open sections; Startup apps says "N apps start with Windows" | — |
| Security: status, scans, startup check, history | Security page | Same page; the protection status is the large sentence | `SecurityPage` |
| Weekly report: weeks, per-game table, driver, history switches | Weekly report | Same page; "Xh played this week" large, the most played game's art behind the week | `ReportPage` |
| **Gear** | | | |
| Mouse: DPI, polling, buttons, profiles, sensitivity converter | Mouse page | Gear screen ▸ Mouse: live raw-input dots and the measured reports a second; "DPI, polling and buttons" → Mouse page (unchanged) | `GearPage`, `RawMouse`, `MousePage` |
| Keyboard: key repeat (Filter Keys), put back | Keyboard page | Gear screen ▸ Keyboard: map lights up as you type, the repeat delay big with a slider (same code as the Keyboard page); full page via "Keyboard settings" | `KeyboardPage.SetRepeat` |
| Crosshair: style, overlay on/off, library, codes, per-game | Crosshair page | Gear screen ▸ Crosshair: length, thickness, gap, colour and on/off over your game's art; the library, codes and everything else via "Crosshair library" | `CrosshairService` |
| Controller, Reaction, Aim, Macros | Gear pages | Links at the top right of the Gear screen, and the Gear tabs on their pages | navigation |
| **Path of Exile 2** | | | |
| Import a build (PoE Vault, pobb.in, poe.ninja, Maxroll, poe2db, PoB code), send to the game's Build Planner, stages, overlay guide | PoE2 page | Unchanged | `Poe2Page` |
| Make your own build | — (new) | PoE2 page ▸ "Make a build": class, ascendancy, skills and supports, passives to aim for (searched by name or effect), the tree planned by shortest path, leveling/mapping/endgame with points and about the level, ascendancy order, gear priorities, notes; "Use this build" makes it the build (Build Planner, stages, overlay all work); the guide then shows the passives in order | `BuildMaker`, `Poe2Maker` |

## Home

**Old place:** Home  
**New place:** Full-screen game world with the session frame-rate line across it; Your games + Recent clips; one status line (PC ready / thing to fix, CPU, GPU, memory, played this week).

| Control | Kind | Code | Tested |
|---|---|---|---|
| Turn on | button | `(built in code, HomePage.cs)` | not yet |
| Not now | button | `(built in code, HomePage.cs)` | not yet |
| See all clips | button | `(built in code, HomePage.cs)` | not yet |
| Fix FPS reading | button | `(built in code, HomePage.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Recent clips, Good evening, Good morning, Good afternoon, Your games, No game played yet, Open Games, Playing now, Your first session of the week, Open game page, About the same as last time, View session, Frame rate over the session, Recent sessions, Played today, Played this week, Clips saved, Most played this week, Open Clips, M26 20 L46 32 L26 44 Z, Your week, Your PC right now, Processor, Graphics, Memory, Storage, Open Health for the whole picture, Quick tools, Clean slate, Keep only the apps you choose, Input lag, Find and fix what adds delay, Startup apps, Choose what starts with Windows, M12 3 V11 M7.2 6.2 A7.5 7.5 0 1 0 16.8 6.2, Speed test, Ping, jitter and download speed

## Games

**Old place:** Games  
**New place:** Full-height game panels (Your games), the open one with its first checks; the three switches along the bottom with "Overlay options" and "Lag check, ping and stutters"; the narrow last panel opens All games (game pages, full switch cards, tools, Add a game, more games, Find something new). Single game page: the panel full window with every check, then the steps in detail, pro settings and delay check.

| Control | Kind | Code | Tested |
|---|---|---|---|
| GameModeSwitch | switch | `Session_Click` | not yet |
| BoostSwitch | switch | `Session_Click` | not yet |
| OverlaySwitch | switch | `Session_Click` | not yet |
| Check my connection | button | `Net_Click` | not yet |
| Check servers | button | `Ping_Click` | not yet |
| Find my stutters | button | `Stutter_Click` | not yet |
| {Binding ProgressText} | button | `Tile_Click` | not yet |
| Show | toggle | `OtherToggle_Click` | not yet |
| View | button | `Suggest_Click` | not yet |
| Back to all games (Esc) | button | `Back_Click` | not yet |
| Remove from my games | button | `RemoveGame_Click` | not yet |
| Undo | button | `AutoUndo_Click` | not yet |
| AutoBtn | button | `Auto_Click` | not yet |
| {Binding Title} | checkbox | `-` | not yet |
| {Binding ActionText} | button | `StepAction_Click` | not yet |
| CheckBtn | button | `Check_Click` | not yet |
| Search your games | input | `PickerSearch_Changed` | not yet |
| Browse for a game's .exe | button | `PickerBrowse_Click` | not yet |
| Cancel | button | `PickerClose_Click` | not yet |
| Ctrl+Shift+O shows or hides it | control (Toggle) | `(built in code, GamesPage.xaml.cs)` | not yet |
| Esc | shortcut | `(built in code, GamesPage.xaml.cs)` | not yet |
| Ctrl+S | shortcut | `(built in code, GamesPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.GamesPage, Auto, Disabled, Games, Left, Horizontal, Center, True, While you play, Game mode, Wrap, Session_Click, Boost while I play, Collapsed, Performance overlay, When something feels off, Lag check, Net_Click, Server ping, Ping_Click, Stutter detective, Stutter_Click, Your games, Tile_Click, Right, Top, False, White, More games Vanta has checklists for, OtherToggle_Click, Find something new, Suggest_Click, Back_Click, All games, RemoveGame_Click, Banner, Bold, Apply the pro settings for me, AutoUndo_Click, Auto_Click, Apply, Lower your delay, NVIDIA Reflex, AMD Anti-Lag 2, Transparent, Hand, StepRow_Click, StepAction_Click, Background, Cursor, Arrow, Check this game's delay, Check_Click, Check delay, Delay, Average FPS, Picker, Black, Add a game, PickerSearch_Changed, PickerRow_Click, Add, PickerBrowse_Click, PickerClose_Click, ·, 1% low FPS, Redistributable, Steamworks, Steam ·, Epic Games ·, Pick the game's .exe, Games (*.exe)/*.exe, Remove, Hide, For you, Free to play, Genre, General steps that work in most games, Added by you · general low-delay checklist, NVIDIA graphics card, AMD graphics card, Intel graphics, Installed, Added by you, Weekly report, NVIDIA's driver didn't take the change, Uncap and boost Roblox, Open Roblox page, Pro settings applied, Check again, Couldn't read the settings file, Already set, Change settings, The settings weren't changed, Restore, Couldn't restore, The delay recorder is missing, The check didn't record, Input to photon, From your input to the frame on screen, Click to photon, From a mouse click to the frame on screen, PC latency, PC latency, reported by the game (Reflex), Top left, Top right, Bottom left, Bottom right, Frame time graph, CPU load, GPU load, GPU temperature, GPU clock, GPU power, Video memory, Clock, Layout, Stacked, One row, Size, Preview

## VALORANT

**Old place:** Games ▸ VALORANT tab  
**New place:** The opened VALORANT panel, full screen (single game page), with its tools.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Watch these deaths | button | `(built in code, ValorantPage.Coach.cs)` | not yet |
| Favorites only | checkbox | `(built in code, ValorantPage.Lineups.cs)` | not yet |
| Both sides | control (Chip) | `(built in code, ValorantPage.Lineups.cs)` | not yet |
| Attack | control (Chip) | `(built in code, ValorantPage.Lineups.cs)` | not yet |
| Defense | control (Chip) | `(built in code, ValorantPage.Lineups.cs)` | not yet |
| Reset | button | `(built in code, ValorantPage.Maps.cs)` | not yet |
| heat | control (Tab) | `(built in code, ValorantPage.Maps.cs)` | not yet |
| rounds | control (Tab) | `(built in code, ValorantPage.Maps.cs)` | not yet |
| Open it by itself when VALORANT starts | switch | `(built in code, ValorantPage.Stats.cs)` | not yet |
| Notify me | switch | `(built in code, ValorantPage.Store.cs)` | not yet |
| 🔍 | control (Chip) | `(built in code, ValorantPage.Tracker.cs)` | not yet |
| Esc | shortcut | `(built in code, ValorantPage.TrackerMatch.cs)` | not yet |
| Clear | button | `(built in code, ValorantPage.TrackerSearch.cs)` | not yet |
| Get a free key | button | `(built in code, ValorantPage.TrackerSearch.cs)` | not yet |
| PC | control (Chip) | `(built in code, ValorantPage.TrackerSearch.cs)` | not yet |
| Console | control (Chip) | `(built in code, ValorantPage.TrackerSearch.cs)` | not yet |
| Use Vanta Color in VALORANT | switch | `(built in code, ValorantPage.Vibrance.cs)` | not yet |
| All match recaps | button | `(built in code, ValorantPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Your enemy highlight colour in VALORANT, Red, Yellow (deuteranopia), Purple (tritanopia), Colour, Brighter shadows, Contrast, Preview, Use another picture, Pictures, VALORANT, Intel, Rating & forecast, Matchmaking, Opponents, Performance, Agents, Maps, Sessions, Teammates, Career, Improvement, Network, Compare, Data checks, Methods, Hidden MMR estimate, Estimated skill, Displayed rank, Unknown, Open VALORANT to read it, Rank vs skill, Confidence, Momentum, Conservative, Expected, Optimistic, Next rank, Immortal, Radiant*, Win chance, RR per win, RR per loss, Back to my real numbers, Rank forecast, RR efficiency, RR per match, Expected from your play, Efficiency, Matches, Lobby, Enemies, Enemy range, Team − enemy, Tougher lobbies, Expected win, Actual win, Matchmaking quality, Player, Your W–L, Kills–deaths vs them, Rounds, Your ACS, Difficulty, Most frequent opponents, You beat them, They beat you, Toughest opponents, From your last 5 matches, Highest-ranked opponents you've met, Expected vs actual, ACS vs expected, ADR vs expected, K/D vs expected, KAST vs expected, Above expected, Won, Lost, Match, Expected ACS, Difference, Expected K/D, K/D, Result, Opponent-adjusted ACS, ACS against higher ranks, Opponent-adjusted performance, Skill fingerprint, Consistency, Consistency index, Vanta Score spread, Exceptional games, Poor games, Agent, Win %, KAST, HS%, FB diff /100, Attack impact, Defense impact, Score, Spread, Best game, Best map, Agent performance, Mechanics, Duels, Opening impact, Duelist, Utility, Initiator, Positioning, Trading, Sentinel, Clutch, Agent picks, Map, Attack rounds won, Defense rounds won, Best agent here, Map performance, What to work on, by map, Suggested session length, After 2 losses in a row, First match after a break, Vanta Score, Sessions and performance, Teammate, Together, Vs expected, Your score with, Without, Their agents, Highest rank, Highest estimated skill, Vanta's estimate, Best agent, Longest win streak, Longest losing streak, Current streak, Vanta Score per 10 matches (trend), Earlier act, Every act, Act, Final rank, Peak, Games, Milestones, Improved, Declined, Within normal swings, Last 10 matches vs the 10 before, Stat, Before, Now, Change, In wins vs in losses, Wins, Losses, When you play best, Time of day, Your plan, Your player network, You, Rank (tier), Peak (tier), Estimated skill (rating), Headshot %, First bloods per match, Clutch %, Compare players, Matches checked, Pass every check, With something to note, What doesn't add up, Hidden MMR estimate (v1), Rank forecast (v1), RR efficiency (v1), Matchmaking quality (v1), Head-to-head (v1), Expected vs actual (v1), Opponent-adjusted ACS (v1), Skill fingerprint (v1), Consistency index (v1), Sessions (v1), Teammates (v1), Agents and maps (v1), Smurf chance, Cheating signals, Not possible from Riot's data, How every number is worked out, Unknown player, Repeated anomalies, Statistical outlier, Private, Likely smurf, MMR above rank, MMR below rank, Level, Playtime, Last seen at, Last ranked, Current, No ranked games this act, This profile is private, Unrated, Not enough data yet, Needs more ranked players, Impact, COACH: WORK ON THIS, Insufficient evidence, Unusual performance, No anomalies, Possible smurf, Unusual, inconclusive, Consistent with rank, Nothing unusual about this account, Win rate, Climbing, Struggling, Even, Elite, Strong, Positive, Average, Below average, Skills, Aims like, Positions like, Utility like, Duels like, Clutches like, Trades like, Get my recent matches, Unknown agent, Competitive acts, CURRENT, Peak rank, Ended, Peak rank that act, Current act, What happened, What it might mean, Match autopsy, Eco, Semi-eco, Semi-buy, Full buy, Elimination, Bomb detonated, Detonate, Spike detonated, Bomb defused, Defuse, Spike defused, Round timer expired, Time ran out, Surrendered, Surrender, Competitive, Premier, Swiftplay, M4 20 L12 3 L20 20 L12 15.5 Z, Controller, All, Deathmatch, Overview, Weapons, Encounters, Vanta insights, Crosshairs, This act, All Acts, Earlier acts, NO DATA FOUND, Show all matches, Top agents, All Agents, All acts, Show less, Show more, Rating, Damage/Round, K/D Ratio, DDΔ/Round, Kills, Deaths, Assists, KAD Ratio, Kills/Round, First Bloods, Flawless Rounds, Aces, Clutches, Multi-kills, First Deaths, Plants, Defuses, Econ Rating, Damage, Vanta score, Round Win %, Role, DDΔ, Best Map, Roles, Top weapons, View All Weapons, Top maps, View All Maps, Accuracy, M11 50 H19 V90 H13Z M21 50 H29 L27 90 H21Z, Head, Legs, All Maps, All Results, Today, Last 7 days, Last 30 days, Last 90 days, All Dates, Clear filters, Match history, All Matches, Load 10 more matches, End of Results, Yesterday, MMM d, Ace, High KAST, Team MVP, Place, Vanta, K/D/A, Open the match, Win % (last 5), RR gained, W - L, Games together · won, Games against · you won, Open their profile, Who you're up against, How you play your agents, Agent tier list in your lobbies, Where I die, Every spot you were killed, Where I get kills, Where you stood for each kill, Where enemies shoot from, Where enemies stood when they killed your team, Show, Attack only, Defense only, Every round type, Pistol rounds, Eco rounds, Half-buy rounds, Full-buy rounds, Won and lost rounds, Rounds won, Rounds lost, The whole round, Early, First 25 seconds, Mid, Late, After 60 seconds, Post-plant, After the plant, Where it happens most, You on this map, Kills per round, Damage per round, Heatmap, Where things happen on each map, Your rounds, What you did and how you died, round by round, Show every round, Pistol, Half buy, No kills, Survived, Replay this round on the map, What to try, Lineups, Add a lineup, Sova, No written lineups yet: opens videos, Stand here, Lands here, Untitled lineup, Remove from favorites, Add to favorites, Open the picture, Throw, Then, Watch it, Save to mine, Saved to My lineups, Edit, Delete, Click again to delete, Easy, Medium, Hard, Edit lineup, Title, Ability, Site, Side, On the map, Steps, Picture added, No picture, Choose a picture, Picture, Save lineup, Cancel, Your coach, It took too long, What to work on, How to fix it, Drill, This week's focus, Make this my focus for the week, See where it happens, What you're doing well, Why you die, Ability usage, You, per round, End focus, Past focuses, Better, Worse, About the same, Too few matches, Your store, Show my store, Refresh, VALORANT Points, Radianite Points, Kingdom Credits, Today's offers, Night Market, Featured bundle, Select, Deluxe, Premium, Ultra, Exclusive, Wishlist, Remove from wishlist, On your wishlist, Add, Unknown item, Bundle, Stats, Stretched res, Store, After-match lobby, No risk, Show the last match's lobby, Match summary, Show the last match's summary, Live smurf warnings, Ban risk, Why you'd turn it on, Why you might leave it off, Show the current lobby, Turn on live smurf warnings?, Turn on, Keep it off, Recent matches, Win, Loss, Also for VALORANT, Match recaps and kill markers on clips, Crosshair, Optimize VALORANT, GPU tuning, Fix stutter guide, Player from your matches, Players, Remove, No console matches yet, Consolas, Copy details, Copied, Average enemy, Average teammate, Toughest enemy, Look up their peak ranks, Enemies you keep meeting, Above your rank, Below your rank, About your rank, Your lobbies' average rank, Your rank in those matches, Find a player, Riot ID, for example Name#NA1, Search, Tracker search, Riot Client, Turn on player search?, Turn it on, Turn it off, Web search is on, Search without the Riot Client, Update, Save key, Tracker web search key saved, Tracker web search key removed, Signed in to Riot, Searching on the web (VALORANT is closed), Get all my older matches, M12 1 L21.5 6.5 V17.5 L12 23 L2.5 17.5 V6.5 Z, M12 6 L17 9 V15 L12 18 L7 15 V9 Z, M5 5 L19 19 M19 5 L5 19 M3 3 H21 V21 H3 Z, M12 3 A9 9 0 1 0 12.01 3 Z M12 7 V12 L15.5 14.5, M6 21 V4 M6 4 H17 L14.5 8 L17 12 H6, Blue, Team A, Team B, Average Rank, Copy, Scoreboard copied, Close (Esc), Scoreboard, Economy, Autopsy, Peak Rank, Their highest rank ever, Match Rank, Their rank in this match, Average combat score, Kills minus deaths, Kills per death, Damage dealt minus taken, per round, Headshot rate, Rounds with a kill, assist, survival or trade, First kills, First deaths, Rounds with 3 or more kills, Queued together, Never ranked, Unranked, View Profile, All Rounds, Dealt, Received, Opponent, Weapon, Share, Bomb, Spike, Melee, Fall, Bank, Loadout, Total, Time, Team ace, Flawless, Thrifty, Closer, Dmg, Econ, Loadout value, and credits left in the bank, Event Log, Knife, Planted, Defused, Show where everyone was, Player Positions, No duels, Kills vs Rival, Top Rivalry, Mismatch A, Mismatch B, Pulse.Pages.ValorantPage, Auto, Bottom, Tabs, Horizontal, Scroller, Disabled, Root, Collapsed, True, False, Your team's buy, Their buy, Spike planted, Previous, Play the round, Next, Your crosshair on console, Keep these the same on both, Enemy highlight color, Brightness and display mode, Voice chat and push-to-talk, YOUR VALORANT, No matches yet, Kills for each death, Combat score, ACS: 200 is about average, Headshots, Of the shots that hit, Damage a round, ADR: 150 is about average, Your last 10 matches against the 10 before, Your form, Draw, Your agents, Your maps, Companion window, Open, LOSS, DRAW, Just now, MMM d, h:mm tt, Round, Your kills, Your loadout, Died, Enemy team

## Roblox

**Old place:** Games ▸ Roblox tab  
**New place:** The opened Roblox panel, full screen.

| Control | Kind | Code | Tested |
|---|---|---|---|
| LaunchSwitch | switch | `Launch_Click` | not yet |
| GpuSwitch | switch | `Gpu_Click` | not yet |
| GameModeSwitch | switch | `GameMode_Click` | not yet |
| AutoCleanSwitch | switch | `AutoClean_Click` | not yet |
| Use Roblox's font | button | `FontReset_Click` | not yet |
| FontPick | dropdown | `-` | not yet |
| Add a font file… | button | `FontFile_Click` | not yet |
| Check my connection | button | `Net_Click` | not yet |
| Max FPS | choice | `Preset_Checked` | not yet |
| Balanced | choice | `Preset_Checked` | not yet |
| Roblox default | choice | `Preset_Checked` | not yet |
| {Binding Label} | choice | `Choice_Click` | not yet |
| Recommended | choice | `NvPreset_Checked` | not yet |
| Change nothing | choice | `NvPreset_Checked` | not yet |
| Remove | button | `NvRemoveImport_Click` | not yet |
| More settings | toggle | `NvMoreToggle_Click` | not yet |
| Setting ID, e.g. 0x10835002 | input | `-` | not yet |
| Value | input | `-` | not yet |
| Add | button | `NvAddCustom_Click` | not yet |
| Use a file exported from NVIDIA Profile Inspector | button | `NvImport_Click` | not yet |
| Undo | button | `NvUndo_Click` | not yet |
| Apply | button | `NvApply_Click` | not yet |
| Show | toggle | `EditorToggle_Click` | not yet |
| FlagName | dropdown | `-` | not yet |
| Clear Roblox cache | button | `Cache_Click` | not yet |
| ApplyBtn | button | `Apply_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.RobloxPage, Auto, Disabled, Roblox, Left, True, Launch Roblox through Vanta, Center, Launch_Click, Run Roblox on the graphics card, Gpu_Click, Game mode while Roblox runs, GameMode_Click, Clean up Roblox automatically, AutoClean_Click, Custom font, Wrap, Top, FontReset_Click, False, FontPick_Opened, FontPick_Changed, FontFile_Click, Settings for one game, Lag check, Net_Click, Settings, Horizontal, Right, Preset, Preset_Checked, Choice_Click, NVIDIA settings for Roblox, NVIDIA only, Collapsed, Applied, NvPreset_Checked, NvRemoveImport_Click, NvChoice_Click, NvMoreToggle_Click, Any setting by ID, NvAddCustom_Click, NvRemoveCustom_Click, NvImport_Click, Import .nip, NvUndo_Click, NvApply_Click, Fast Flag editor, EditorToggle_Click, AddFlag_Click, RemoveFlag_Click, Cache_Click, Apply_Click, Apply to Roblox, On, Off, Vanta can't find Roblox, Use Vanta, That didn't work, Roblox is open, Removed Roblox's graphics card preference, Segoe UI, Pick a font, Fonts, Roblox font: back to Roblox's own, Same as above, Fewer settings, Ultra Low, Max pre-rendered, Change NVIDIA settings for Roblox?, NVIDIA settings weren't changed, Restored Roblox's NVIDIA settings, Couldn't restore, Import an NVIDIA Profile Inspector file, NVIDIA profile, All files, Couldn't read that file, Nothing to use in that file, Apply now, Hide

## Path of Exile 2

**Old place:** Games ▸ Path of Exile 2 tab  
**New place:** The opened Path of Exile 2 panel, full screen (build guide inside).

| Control | Kind | Code | Tested |
|---|---|---|---|
| Esc | shortcut | `(built in code, Poe2Page.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Try again, PoE Vault, Path of Building code, Path of Exile 2 build guide, Build link or Path of Building code, Import, Change build, Update in game, Add to the game's Build Planner, Skills, Passives, Keystones and ascendancy, Notables (new this stage marked +), Notables, Gear, Weapon 1, Weapon 2, Weapon 1 Swap, Helmet, Body Armour, Gloves, Boots, Amulet, Ring 1, Ring 2, Belt, Flask, Charm, UNIQUE, RARE, MAGIC, How to get it, Segoe Fluent Icons, Segoe MDL2 Assets, In game, Show the guide over the game, Notes from the guide, Show all, Vanta build guide, Show the guide, Fold the guide, Look for (click for how to get it), Close, Mods to look for, Copy name, Copied, Open trade site

## Clips

**Old place:** Clips  
**New place:** Clips opens on your newest clip (paused), filling the window: game · when · keeping, the name huge, Save and Share link, "…" for the rest, the trim strip, one quiet line (time, kills and deaths, input overlay, sound), the shelf of your 6 newest clips. The shelf's last tile (or Esc) opens All clips: the library with status, search, sort, filters, select, import and settings, unchanged. With Clips off or no clips, Clips opens on the library as before.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Bring in clips from Medal, NVIDIA, Xbox Game Bar, Outplayed or any folder | button | `Import_Click` | not yet |
| Change | button | `Folder_Click` | not yet |
| Open your clips folder | button | `OpenFolder_Click` | not yet |
| EnableBtn | button | `Enable_Click` | not yet |
| SaveNowBtn | button | `SaveNow_Click` | not yet |
| SessionNowBtn | button | `SessionNow_Click` | not yet |
| Test what Clips costs | button | `Cost_Click` | not yet |
| SettingsBtn | button | `Settings_Click` | not yet |
| Turn Clips off | button | `Disable_Click` | not yet |
| Back to your clips | button | `Settings_Click` | not yet |
| More settings | toggle | `More_Click` | not yet |
| GameAudioSwitch | switch | `Setting_Click` | not yet |
| MicSwitch | switch | `Setting_Click` | not yet |
| main | button | `Hotkey_Click` | not yet |
| quick | button | `Hotkey_Click` | not yet |
| QuickSwitch | switch | `Setting_Click` | not yet |
| shot | button | `Hotkey_Click` | not yet |
| ShotSwitch | switch | `Setting_Click` | not yet |
| session | button | `Hotkey_Click` | not yet |
| SessionSwitch | switch | `Setting_Click` | not yet |
| mark | button | `Hotkey_Click` | not yet |
| MarkSwitch | switch | `Setting_Click` | not yet |
| link | button | `Hotkey_Click` | not yet |
| LinkKeySwitch | switch | `Setting_Click` | not yet |
| AutoClipSwitch | switch | `Setting_Click` | not yet |
| HighlightsSwitch | switch | `Setting_Click` | not yet |
| InstantLinksSwitch | switch | `Setting_Click` | not yet |
| Open profile | button | `Profile_Click` | not yet |
| Sign in with Discord | button | `Account_Click` | not yet |
| Anonymous | input | `-` | not yet |
| RecapSwitch | switch | `Setting_Click` | not yet |
| OnlyGamingSwitch | switch | `Setting_Click` | not yet |
| DiskSwitch | switch | `Setting_Click` | not yet |
| TraySwitch | switch | `Setting_Click` | not yet |
| StartupSwitch | switch | `Startup_Click` | not yet |
| SeparateMicSwitch | switch | `Setting_Click` | not yet |
| InputSwitch | switch | `Setting_Click` | not yet |
| PadViewerBox | input | `-` | not yet |
| VoicePhraseBox | input | `-` | not yet |
| VoiceSwitch | switch | `Setting_Click` | not yet |
| AppTracksSwitch | switch | `Setting_Click` | not yet |
| CursorSwitch | switch | `Setting_Click` | not yet |
| SoundSwitch | switch | `Setting_Click` | not yet |
| PopupSwitch | switch | `Setting_Click` | not yet |
| OpenAfterSwitch | switch | `Setting_Click` | not yet |
| SaveAutoSwitch | switch | `Setting_Click` | not yet |
| NowSaveBtn | button | `SaveNow_Click` | not yet |
| Show all clips | button | `MatchFilterClear_Click` | not yet |
| DeleteSelectedBtn | button | `DeleteSelected_Click` | not yet |
| Select | toggle | `Select_Click` | not yet |
| Open folder | button | `OpenFolder_Click` | not yet |
| Search clips | input | `ClipFilter_Changed` | not yet |
| Rename | button | `CardRename_Click` | not yet |
| Show in folder | button | `CardReveal_Click` | not yet |
| Delete this clip | button | `CardDelete_Click` | not yet |
| Copy a link that plays right in Discord (makes one if the clip doesn't have one yet) | button | `CardLink_Click` | not yet |
| Save it to your clips folder, in a folder for the game, at full quality | button | `CardSave_Click` | not yet |
| Favorite | button | `CardFav_Click` | not yet |
| RenameBox | input | `RenameBox_TextChanged` | not yet |
| Close | button | `PlayerClose_Click` | not yet |
| Full screen (F) | button | `Full_Click` | not yet |
| Play or pause (Space) | button | `PlayPause_Click` | not yet |
| Mute any sound in this clip | button | `AudioBtn_Click` | not yet |
| Favorite (kept when the storage limit is reached) | button | `Fav_Click` | not yet |
| Name this clip | button | `Rename_Click` | not yet |
| Delete (Del) | button | `Delete_Click` | not yet |
| Shrunk to fit Discord's free 10 MB limit: a little below the original clip's quality. | button | `Discord_Click` | not yet |
| The full-quality file on your clipboard: paste it in Discord or any chat with Ctrl+V (saves it first if it isn't yet) | button | `CopyFile_Click` | not yet |
| Put the whole clip in your clips folder, in a folder for the game, at full quality | button | `Save_Click` | not yet |
| Save trimmed copy | button | `Trim_Click` | not yet |
| Vertical, slow motion, GIF, picture | button | `ExportMore_Click` | not yet |
| Mute | button | `(built in code, ClipsPage.xaml.cs)` | not yet |
| Esc | shortcut | `(built in code, ClipsPage.xaml.cs)` | not yet |
| Ctrl+V | shortcut | `(built in code, ClipsPage.xaml.cs)` | not yet |
| Use this name | button | `(built in code, LinkNameDialog.cs)` | not yet |
| Stay anonymous | button | `(built in code, LinkNameDialog.cs)` | not yet |
| Alt+F11 | shortcut | `(built in code, ClipToast.cs)` | not yet |
| Esc | shortcut | `(built in code, InputOverlayView.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.ClipsPage, ClipCardW, ClipThumbH, Button, Cursor, Hand, Foreground, Width, Height, Background, Transparent, Template, Bd, Center, True, On, Opacity, White, Auto, Bottom, Stretch, Import_Click, Horizontal, Import clips, Clips folder, Right, Folder_Click, Left, OpenFolder_Click, Medium, Wrap, Disabled, Scroll, Scroll_Changed, Clips, Beta, Bold, Your graphics card does the work, Easy on your SSD, No account, no ads, no feed, Trim it, send it, Enable_Click, Turn on Clips, Collapsed, Top, SaveNow_Click, Save clip now, SessionNow_Click, Start recording, Cost_Click, Settings_Click, Settings, Disable_Click, More_Click, Replay length, Quality, Game sound, Setting_Click, Microphone, Which microphone, Save hotkey, Hotkey_Click, Hotkey_KeyDown, Quick clip hotkey, Screenshot hotkey, Record a session, Bookmark hotkey, Copy link hotkey, Auto clip big plays, VALORANT highlights, Have links ready, Vanta account, Profile_Click, Account_Click, Delete my Vanta account, Underline, DeleteAccount_Click, Your name on links, LinkName_Changed, Match recaps, Resolution, Frame rate, Bitrate, Video format, Record, Display, Storage limit, Behaviour, Startup_Click, Overlay position, Overlay keys, Overlay size, Overlay style, False, Controller overlay from gamepadviewer, PadViewer_LostFocus, Sound sync, Voice clipping (beta), VoicePhrase_LostFocus, Record the mouse cursor, Play a sound when a clip is saved, Show a small &quot;Clip saved&quot; popup, Popup position, Save every clip to my clips folder right away, MatchFilterClear_Click, All clips, DeleteSelected_Click, Select_Click, ClipFilter_Changed, Margin, Clip_Click, Card_Enter, Card_Leave, CardClip_SizeChanged, Thumb, Clipped automatically, Not saved, CardRename_Click, CardReveal_Click, CardDelete_Click, CardLink_Click, Ic, Tx, CardSave_Click, CardFav_Click, ScaleX, ScaleY, Clip title, IBeam, TitleField_Click, RenameBox_KeyDown, RenameBox_LostFocus, RenameBox_TextChanged, RenameBox_Focus, PlayerClose_Click, Black, VideoGrid_SizeChanged, Player, Manual, Player_Opened, Player_Ended, PlayPause_Click, Video_MouseDown, None, Full_Click, Timeline, Kill, Death, AudioBtn_Click, Audio, Fade, Fav_Click, Rename_Click, Reveal_Click, Delete_Click, Help, Link_Click, Share link, Discord_Click, Discord copy (under 10 MB), CopyFile_Click, Copy file, Save_Click, Save, Trim_Click, ExportMore_Click, More ways to save, Copy link, Today, Yesterday, Last week, MMMM yyyy, Turned on Clips, Clips couldn't be set up, Turned off Clips, Remove the recording engine too?, Remove it, Keep it, Recording, Ready: waiting for a game, Clips needs attention, HEVC, H.264, Light, Balanced, High, Windows default, Chosen microphone (unplugged), Native, In sync, No limit, Top right, Top left, Bottom right, Bottom left, Shooter keys, Left of keyboard, WASD only, Small, Large, The game, Whole screen, Native resolution, Clip saved, Your clip popup shows here, Fewer settings, Pick where clips are saved, Videos ›, Print Screen is kept for Windows' Snipping Tool, Add Ctrl, Alt or Shift (or use an F key), Already used by another Vanta hotkey, Win, Loss, Finished, Played, Started, Score, HS%, Mode, Play, Avg FPS, No clips saved this session, All, Favorites, Newest, Oldest, Largest, Save copy with your sound mix, Save a copy, Sound, Off, Audio (mixed), Unfavorite, Exit full screen (Esc), Cutting the clip, Saving the trimmed copy, Trimmed copy saved, Didn't finish, Trimming didn't work, Uploading, Sharing a link, Done, Link copied, Share clips as links?, Share, Cancel, Getting the clip ready, The link didn't work, Sign out, Signed out, Waiting for Discord… (cancel), Delete your Vanta account?, Delete account, Account deleted, Shrinking to fit Discord, Making a Discord copy, Ready for Discord, The Discord copy didn't work, No Medal, NVIDIA or Game Bar clips found, Choose a folder with clips, Import, Bringing in your clips, Importing clips, Clips imported, The import didn't finish, Vertical for TikTok / Shorts, Slow motion (0.5×), The selected part at half speed, Super slow (0.25×), Best from clips recorded at 120 fps or more, Up to 15 seconds, small enough to post anywhere, Save this frame as a picture, Full size PNG of where the video is paused, Saved, That didn't work, Xbox, Keyboard and mouse, Start a game first, Start, Delete, Some clips weren't deleted, Delete this clip?, Couldn't delete the clip, Ace, Couldn't rename the clip, Saving the clip, Saving, Saving didn't work, Copying the file, Library, Auto clips, Games, Clip settings, Clips from your matches, PART_VerticalScrollBar, Drain, Vanta

## Diagnose

**Old place:** PC ▸ Diagnose  
**New place:** PC screen: "N things to fix" line with Show the steps / Run checkup; hardware rows.

| Control | Kind | Code | Tested |
|---|---|---|---|
| RunBtn | button | `Run_Click` | not yet |
| How to fix it, step by step | toggle | `-` | not yet |
| {Binding ActionText} | button | `FindingAction_Click` | not yet |
| Apply safe tweaks | button | `Recommended_Click` | not yet |
| Measure your game | button | `Measure_Click` | not yet |
| Check for malware | button | `Security_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Run again, Processor, Graphics, Memory, Windows, Up time, Pulse.Pages.DiagnosePage, Auto, Disabled, Diagnose, Left, True, Checkup, Collapsed, Center, Run_Click, Stretch, Horizontal, Run checkup, This PC, Right now, CPU, Right, What Vanta found, Top, Bold, FindingAction_Click, Problem, Background, Foreground, Check, Unknown, Next steps, Recommended_Click, Normal, Measure_Click, Security_Click, not run yet

## Health

**Old place:** PC ▸ Health  
**New place:** PC screen rows (live lines and bars); a row opens in place with details, top apps, Copy specs.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Copy specs | button | `(built in code, MonitorPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.MonitorPage, Auto, Health, Scroller, Disabled, Root, Processor, Graphics card, Memory, Storage, Network, Down and up, right now, Vanta itself, The app and its recorder, Health check, Using the most right now, Graphics, Motherboard, Monitor, Windows, On for, This PC, Specs copied, Temperature, Power, Fan, Held back by, Power limit, Drive activity, Mb/s

## Tweaks

**Old place:** PC ▸ Tweaks  
**New place:** PC ▸ Boost: one large sentence ("N safe tweaks ready"), clean list, details expand in place.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Apply safe recommended | button | `ApplyRecommended_Click` | not yet |
| Fits this PC | choice | `Chip_Checked` | not yet |
| All | choice | `Chip_Checked` | not yet |
| Gaming | choice | `Chip_Checked` | not yet |
| Performance | choice | `Chip_Checked` | not yet |
| Network | choice | `Chip_Checked` | not yet |
| Input &amp; controllers | choice | `Chip_Checked` | not yet |
| Privacy &amp; security | choice | `Chip_Checked` | not yet |
| Visual | choice | `Chip_Checked` | not yet |
| Storage | choice | `Chip_Checked` | not yet |
| Search tweaks… | input | `Search_TextChanged` | not yet |
| How it works | toggle | `-` | not yet |
| Measure in my game | button | `Measure_Click` | not yet |
| {Binding SourceUrl} | button | `Source_Click` | not yet |
| Turn on or off. Turning off restores your previous setting. | switch | `Switch_Click` | not yet |
| This PC may not benefit | popup | `Confirm` | not yet |
| Apply “{t.Title}”? | popup | `Confirm` | not yet |
| That change didn't go through | popup | `Alert` | not yet |
| Apply {todo.Count} recommended tweak{(todo.Count == 1 ? | popup | `Confirm` | not yet |
| Applied {ok} of {todo.Count} | popup | `Alert` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.TweaksPage, Auto, Tweaks, Left, Horizontal, Center, Top, ApplyRecommended_Click, Chips, Cat, True, Chip_Checked, Input, Privacy, Search, Search_TextChanged, Disabled, Transparent, Hand, Card_Click, Click for how it works, Measure_Click, Details, Border, Visibility, Collapsed, Opacity, Visible, What it does, What it changes, What to expect, Downsides, Source, Source_Click, Wrap, Switch_Click, Creating a safety restore point, Couldn't create a restore point (, Apply anyway, Apply, Apply all, Applying tweaks

## Input lag

**Old place:** PC ▸ Input lag  
**New place:** PC ▸ Boost: one large verdict, ranked causes.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Check again | button | `(built in code, LagPage.cs)` | not yet |
| Fix all | button | `(built in code, LagPage.cs)` | not yet |
| NVIDIA's driver didn't take every change | popup | `Alert` | not yet |
| Fix everything? | popup | `Confirm` | not yet |
| Mostly done | popup | `Alert` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Input lag, Using your processor right now, Nothing adding lag

## GPU tuning

**Old place:** PC ▸ GPU tuning  
**New place:** PC ▸ Boost: the graphics row opened full screen; risk notice and lock kept.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Open the guide | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| Got it | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| I understand the risks | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| Show the risks again | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| Cap the core clock (for undervolting) | switch | `(built in code, GpuPage.xaml.cs)` | not yet |
| Apply | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| Reset to stock | button | `(built in code, GpuPage.xaml.cs)` | not yet |
| Apply my tune when Vanta starts | switch | `(built in code, GpuPage.xaml.cs)` | not yet |
| Stock | control (Preset) | `(built in code, GpuPage.xaml.cs)` | not yet |
| Efficient | control (Preset) | `(built in code, GpuPage.xaml.cs)` | not yet |
| Quiet | control (Preset) | `(built in code, GpuPage.xaml.cs)` | not yet |
| Max power | control (Preset) | `(built in code, GpuPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.GpuPage, Auto, GPU tuning, Scroller, Disabled, Root, GPU tuning needs an NVIDIA graphics card, Safety net, NVIDIA, Live · tune on, Live · stock, Core clock, Memory clock, Temperature, Power, GPU load, Fan, Video memory, Held back by, Before you tune: the risks, What can go wrong, How Vanta keeps you safe, GPU tuning risks accepted, Hide the risks, Quick presets, How the card came, Manual tuning, Power limit, Core clock offset, Memory clock offset, Clock cap, How to undervolt, Apply this tune at startup?, Turn on, Cancel, Some settings didn't apply, GPU back to stock, GPU tune applied

## Measure

**Old place:** PC ▸ Measure  
**New place:** PC ▸ Test: one step at a time, large before and after.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Change | button | `ChangePlan_Click` | not yet |
| Quick · 3 runs each | choice | `Mode_Checked` | not yet |
| Standard · 5 runs each | choice | `Mode_Checked` | not yet |
| Thorough · 7 runs each | choice | `Mode_Checked` | not yet |
| StartBtn | button | `Start_Click` | not yet |
| Cancel test | button | `CancelTest_Click` | not yet |
| RecordBtn | button | `Record_Click` | not yet |
| Restart PC now | button | `Restart_Click` | not yet |
| See results | button | `Finish_Click` | not yet |
| Keep the tweak | button | `Keep_Click` | not yet |
| Undo the tweak | button | `Undo_Click` | not yet |
| Test | button | `Pad_Click` | not yet |
| Check | button | `Boot_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.MeasurePage, Border, Width, Height, Background, Margin, Center, Foreground, Tile, Padding, Auto, Disabled, Measure, Left, True, Collapsed, Horizontal, Bold, Choose a tweak, Pick_Changed, On, Start your game, ChangePlan_Click, Mode, Mode_Checked, Top, False, Start_Click, Start test, Right, CancelTest_Click, Record_Click, Record run, Restart_Click, Finish_Click, Keep_Click, Undo_Click, Quick checks, Controller, Pad_Click, Mouse, Mouse_Click, Background CPU, Cpu_Click, Boot time, Boot_Click, ·, Start, This PC may not benefit, Test anyway, Warm-up, Tweak off, Tweak on, All runs recorded, Restart needed, Warm-up run (not counted) · tweak off, Game isn't running, That run didn't record, Restart now?, Restart, Cancel this test?, Keep testing, Helped, Hurt, Not enough data, No measurable change, No controller found

## Speed test

**Old place:** PC ▸ Speed test  
**New place:** PC ▸ Test: live line like Home, gaming verdict first.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Stop | button | `(built in code, SpeedTestPage.xaml.cs)` | not yet |
| Test again | button | `(built in code, SpeedTestPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.SpeedTestPage, Auto, Speed test, Scroller, Disabled, Root, Download, Upload, Ping, Idle ping: nothing else using the connection, Ping while downloading, Ping while uploading, Your provider, Shown after a test, Cloudflare, Nearest server, Start test, Mbps, Jitter, Packet loss, Lag when busy, Bufferbloat, How to make it better, Your connection, What to do, easiest first, What this checks, Download & upload, Ping & jitter, A gaming verdict, How to fix it, Earlier tests, When, Loss, Busy lag

## Weekly report

**Old place:** PC ▸ Weekly report  
**New place:** PC ▸ Overview: recap with full-screen art, one large number at a time; history switches move to Settings ▸ Privacy (linked here).

| Control | Kind | Code | Tested |
|---|---|---|---|
| Clear play history | button | `(built in code, ReportPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

This week, Last week, Week, Later ›, Game, Played, Average FPS, Your last games, Did your tweaks help?, Test one tweak properly, After your last update, Driver, Windows, Clean driver install guide, Graphics driver, NVIDIA, AMD Software, Intel's support page, Your card's maker, Open the NVIDIA app, Get the NVIDIA app  ↗, Driver page  ↗, Clean install guide, Check again, What Vanta keeps, Count play time, Count FPS while you play, Show a summary when a game closes, Tell me when a new driver is out, Clear play history?, Clear, Cancel, Pulse.Pages.ReportPage, Auto, Weekly report, Scroller, Disabled, Root

## Debloat

**Old place:** PC ▸ Debloat  
**New place:** PC ▸ Clean up: one large number, full-width drive bar, clean list.

| Control | Kind | Code | Tested |
|---|---|---|---|
| {Binding Name} | checkbox | `-` | not yet |
| Show | button | `ShowFile_Click` | not yet |
| Scan again | button | `Rescan_Click` | not yet |
| FreeBtn | button | `Free_Click` | not yet |
| GB | input | `GoalBox_Changed` | not yet |
| Show me what to remove | button | `GoalPlan_Click` | not yet |
| Cancel | button | `GoalCancel_Click` | not yet |
| {Binding Title} | checkbox | `-` | not yet |
| GoalMoreBtn | button | `GoalMore_Click` | not yet |
| GoalFreeBtn | button | `GoalFree_Click` | not yet |
| Untick all | button | `GoalClear_Click` | not yet |
| {Binding Glyph} | checkbox | `-` | not yet |
| {Binding ActionText} | button | `Action_Click` | not yet |
| Suggested | choice | `AppTab_Checked` | not yet |
| Games | choice | `AppTab_Checked` | not yet |
| All programs | choice | `AppTab_Checked` | not yet |
| Already removed | choice | `AppTab_Checked` | not yet |
| Search apps | input | `AppSearch_Changed` | not yet |
| Clear | button | `BulkClear_Click` | not yet |
| BulkBtn | button | `BulkRemove_Click` | not yet |
| Remove | button | `RemoveApp_Click` | not yet |
| ShowMoreBtn | button | `ShowMore_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.DeclutterPage, Transparent, Hand, Row_Click, Auto, False, Center, ShowFile_Click, Disabled, Debloat, Left, True, Your C: drive, Horizontal, Bold, Bottom, Rescan_Click, Free_Click, Free space, Free up to a goal, I want, GoalBox_Changed, GB free, GoalPlan_Click, Collapsed, GoalCancel_Click, Wrap, GoalRow_Click, GoalMore_Click, GoalFree_Click, Free the ticked items, GoalClear_Click, Quick clean, Action_Click, Old installers in Downloads, Big files you haven't touched in 6 months, Apps and games, Right, AppTab_Checked, Game, All, Leftover, AppSearch_Changed, Top, BulkClear_Click, BulkRemove_Click, Remove selected, RemoveApp_Click, Removed, ShowMore_Click, ·, Clean, Hibernation file, Old Windows update files, Previous Windows installation, Open Windows cleanup, About, Recommended, Already tidy, Free, Free up space?, In use by open apps, Move files to the Recycle Bin, Turn off hibernation, Cleaning your PC, Not changed, Clean old Windows update files, Done, Didn't finish, Nothing could be removed right now, Cleanup stopped, Removing apps, Freeing space, Stopped, Follow the uninstaller's window, In use or blocked

## Clean slate

**Old place:** PC ▸ Clean slate  
**New place:** PC ▸ Clean up: nothing preselected, red Remove, confirm by name, restore point must succeed.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Turn all off | button | `(built in code, CleanSlatePage.cs)` | not yet |
| Remove the rest | button | `(built in code, CleanSlatePage.cs)` | not yet |
| Delete the rest | button | `(built in code, CleanSlatePage.cs)` | not yet |
| Keep all | button | `(built in code, CleanSlatePage.cs)` | not yet |
| Mostly done | popup | `Alert` | not yet |
| Delete {0} items for good? | popup | `Confirm` | not yet |
| {Loc.T( | popup | `Confirm` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Clean slate, Windows clutter, What's installed, Search programs, Your files, Programs, Program, Leftover, Games, Game, Extras that came with Windows or your PC, Suggested, Microsoft Store apps, Store, Kept so Windows and your games keep working, Protected, Keep, Keeping, Will be removed, All off, Turned off, Keep none, MMM d, yyyy, Nothing to delete, Yes, delete them, Cancel, Deleting your files, Everything stays, Remove, Remove them, Removed, Done, Couldn't remove

## Startup apps

**Old place:** PC ▸ Startup apps  
**New place:** PC ▸ Clean up: one line per app with icon and switch; details expand.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Show file location | button | `Locate_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Safe, Couldn't change that, Pulse.Pages.StartupPage, Auto, Startup apps, Left, Horizontal, Top, Center, Disabled, True, Locate_Click, Switch_Click, ·

## Keep it fresh

**Old place:** PC ▸ Keep it fresh  
**New place:** PC ▸ Clean up.

| Control | Kind | Code | Tested |
|---|---|---|---|
| CheckBtn | button | `Check_Click` | not yet |
| Make this the new baseline | button | `Rebase_Click` | not yet |
| WeeklySwitch | switch | `Weekly_Click` | not yet |
| {Binding ActionText} | button | `Action_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

No snapshot yet, Save snapshot, Check now, Baseline saved, As good as your baseline, MMM d, HH:mm, Saved a baseline snapshot, Make this the new baseline?, Save as baseline, Couldn't change the weekly tune-up, Pulse.Pages.FreshPage, Auto, Disabled, Keep it fresh, Left, True, Your baseline, Horizontal, Check_Click, Rebase_Click, Collapsed, Working, Weekly tune-up, Center, Right, Weekly_Click, What changed, Top, Action_Click, Over time

## Security

**Old place:** PC ▸ Security  
**New place:** PC ▸ Protect: one large status, one main button.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Refresh | button | `Refresh_Click` | not yet |
| Checks the places malware usually lives. A few minutes. | button | `Scan_Click` | not yet |
| Checks every file on every drive. Can take an hour or more. | button | `Scan_Click` | not yet |
| file | button | `Scan_Click` | not yet |
| update | button | `Scan_Click` | not yet |
| Restarts into a scan that runs before Windows starts, to catch rootkits that hide while Windows runs. | button | `Scan_Click` | not yet |
| Cancel | button | `CancelScan_Click` | not yet |
| Run check | button | `Audit_Click` | not yet |
| Flagged only | choice | `AuditFilter_Checked` | not yet |
| Everything checked | choice | `AuditFilter_Checked` | not yet |
| Scan with Defender | button | `ScanItem_Click` | not yet |
| Look up on VirusTotal | button | `VirusTotal_Click` | not yet |
| Show file | button | `ShowItem_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Microsoft Defender isn't your active antivirus, Protected, Threats need your attention, Protection needs attention, OFF — turn it back on in Windows Security, Choose a file to scan, Restart into an offline scan?, Restart and scan, Quick scan, Full scan, Updating definitions, Scanning, Pulse.Pages.SecurityPage, Auto, Disabled, Security, Left, True, Top, Center, Refresh_Click, Scan with Microsoft Defender, Scan_Click, Normal, Scan a file, Update, Offline scan, Collapsed, Horizontal, Right, CancelScan_Click, Startup and hiding-place check, Audit_Click, Audit, AuditFilter_Checked, ScanItem_Click, VirusTotal_Click, ShowItem_Click, What Defender has found, a few minutes, an hour or more, pick any file, virus definitions, restarts the PC, ·

## Undo & restore

**Old place:** PC ▸ Undo & restore  
**New place:** PC ▸ Protect: clean timeline; 3 app settings move to Settings with their warnings.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Create one now | button | `CreateRp_Click` | not yet |
| Open System Restore | button | `OpenRestore_Click` | not yet |
| Open Vanta's backup folder | button | `OpenData_Click` | not yet |
| AutoRp | switch | `AutoRp_Click` | not yet |
| NoPromptSwitch | switch | `NoPrompt_Click` | not yet |
| Save settings to a file | button | `ExportSettings_Click` | not yet |
| Restore from a file | button | `ImportSettings_Click` | not yet |
| StartupSwitch | switch | `Startup_Click` | not yet |
| TraySwitch | switch | `Tray_Click` | not yet |
| Undo everything | button | `UndoAll_Click` | not yet |
| Undo | button | `Undo_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.SafetyPage, Auto, Disabled, Undo &amp; restore, Left, True, Windows restore point, Horizontal, CreateRp_Click, OpenRestore_Click, Automatic safety net, OpenData_Click, Top, AutoRp_Click, Open without the admin prompt, Wrap, NoPrompt_Click, Move your settings to another PC, ExportSettings_Click, ImportSettings_Click, Start Vanta with Windows, Startup_Click, Tray_Click, Tweaks Vanta has applied, Center, Right, UndoAll_Click, Undo_Click, Activity, Opens without the admin prompt, Asks for admin rights again, Vanta settings, Restore these settings?, Restore and restart, Cancel, Creating a restore point, Couldn't create a restore point, Undoing tweaks

## PC guide

**Old place:** Gear ▸ PC guide  
**New place:** PC ▸ Guides.

| Control | Kind | Code | Tested |
|---|---|---|---|
| ‹ | button | `(built in code, GuidePage.Guides.cs)` | not yet |
| Close | button | `(built in code, GuidePage.Hardware.cs)` | not yet |
| Put it in the builder | button | `(built in code, GuidePage.Hardware.cs)` | not yet |
| Back to my PC | button | `(built in code, GuidePage.Hardware.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.GuidePage, Auto, PC guide, Right, Center, Horizontal, Bottom, Tabs, Scroller, Disabled, Guides, Hardware, Make it smoother, Prices, Best gear, Prebuilt PCs, News, Source, What actually makes games smoother, Skip these, Huge, High, Medium, Open in Vanta, What hardware costs right now, Graphics cards, Average above launch price, Best deal now, MMMM yyyy, Memory, Upgrade smart, All, Launch price, Best price now, Lowest ever (hover), Cheapest, Average, Newer PCs (AM5, Intel 12th gen and up), Older PCs (AM4, Intel up to 14th gen), Upgrading without paying shortage prices, What reviewers rate best, Where to buy a ready-made PC, Makers, Before you buy, Before you buy a prebuilt, check for, What's happening with PC hardware, RAM, GPU, Storage, Coming, Big story, Step-by-step guides, Easy, Done, Featured guide, Continue, Start the guide, For another graphics card brand, All guides, Start over, All done, In this guide, NVIDIA, Intel, Start this guide over?, Cancel, Sources, Mark as done, Tip, Careful, Look up a part, CPU, Graphics, For DDR4 boards (AMD AM4, Intel up to 14th gen), Top gaming, High end, Mid range, Entry level, DDR5-7200, About the same, IN YOUR PC AT 1080p, Valorant, Fortnite, Counter-Strike 2, Cyberpunk 2077, Build a PC, DDR4-3200, Two sticks or more (dual channel), One stick (single channel), Low end, Basic, Competitive, Frame rates to expect, GAME, SETTINGS, CPU-limited

## Mouse

**Old place:** Gear ▸ Mouse  
**New place:** Gear ▸ Mouse: live dot test fills the screen, one big number (DPI); device photo or name; profiles, buttons and converter one click away.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Configure | button | `(built in code, MousePage.Devices.cs)` | not yet |
| Open | button | `(built in code, MousePage.Devices.cs)` | not yet |
| + | button | `(built in code, MousePage.Devices.cs)` | not yet |
| Devices | button | `(built in code, MousePage.Devices.cs)` | not yet |
| − | button | `(built in code, MousePage.Devices.cs)` | not yet |
| Apply | button | `(built in code, MousePage.Devices.cs)` | not yet |
| Copy details | button | `(built in code, MousePage.Devices.cs)` | not yet |
| motionSync | control (Toggle) | `(built in code, MousePage.Devices.cs)` | not yet |
| angleSnapping | control (Toggle) | `(built in code, MousePage.Devices.cs)` | not yet |
| rippleControl | control (Toggle) | `(built in code, MousePage.Devices.cs)` | not yet |
| debounce | control (Option) | `(built in code, MousePage.Devices.cs)` | not yet |
| sleep | control (Option) | `(built in code, MousePage.Devices.cs)` | not yet |
| Save mouse into profile | button | `(built in code, MousePage.Profiles.cs)` | not yet |
| Unlink | button | `(built in code, MousePage.Profiles.cs)` | not yet |
| Link game | button | `(built in code, MousePage.Profiles.cs)` | not yet |
| Copy from the mouse | button | `(built in code, MousePage.Profiles.cs)` | not yet |
| Use onboard memory | button | `(built in code, MousePage.Profiles.cs)` | not yet |
| Switch profiles by game | control (SwitchRow) | `(built in code, MousePage.Profiles.cs)` | not yet |
| Esc | shortcut | `(built in code, MousePage.Profiles.cs)` | not yet |
| Devices | choice | `View_Checked` | not yet |
| Sensitivity converter | choice | `View_Checked` | not yet |
| FromGame | dropdown | `-` | not yet |
| FromSens | input | `Input_Changed` | not yet |
| FromDpi | input | `Input_Changed` | not yet |
| ⇄ | button | `Swap_Click` | not yet |
| ToGame | dropdown | `-` | not yet |
| ToDpi | input | `Input_Changed` | not yet |
| Copy | button | `Copy_Click` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Profile, Use, Done, Edit, Duplicate, Delete, Vanta, On now, Default, New profile, Copy to share, Copied, Paste a profile, Pasted profile, Name, Default profile, Games, DPI, Start on, Keep, Polling rate, Low, Medium, High, Lift-off distance, On, Off, Motion sync, Angle snapping, Ripple control, Sensor, Click debounce, Buttons, Normal, Middle button, Back (mouse 4), Forward (mouse 5), Wheel tilt left, Wheel tilt right, Disabled, Mouse, Left click, Right click, Middle click, Double click, Scroll up, Scroll down, Shortcuts, Paste, Cut, Undo, Redo, Switch app (Alt+Tab), Task view, Show desktop, Screenshot (snip), Close tab, Reopen closed tab, Browser back, Browser forward, Media, Play / pause, Next track, Previous track, Volume up, Volume down, Mute, Next profile, Previous profile, Button jobs are on, Press a key or a shortcut… (Esc to cancel), Back, Forward, Tilt left, Tilt right, Next DPI, Previous DPI, Cycle DPI, Default DPI, DPI Shift, Cycle profiles, G-Shift, Battery indicator, Custom, Media key, Macro, Set in another app, Host, Onboard, G-Shift layer, Power mode, Eco, Ultra, Sensor mode, Auto, Surface tuning, Hybrid, Optical, Click switches, Performance mode, Hyper mode, Turbo mode, Long-range wireless, Jitter filter, Slam-click filter, Modes, Angle tuning, Ratchet, Freespin, Wheel, Reverse, Scroll direction, Smooth scrolling, Reverse scrolling, Wheel acceleration, Reverse thumb wheel, Scrolling, Onboard slot, Haptic feedback, Haptic strength, Receiver light, Name on the mouse, Keyboard, Headset, Receiver, Profiles, Connected, Not connected, Hz, Open it to read its settings, Add device, Connecting, No answer, Details, Overview, Performance, Lighting, Advanced, On the mouse, Sensitivity, Battery, Unknown, Onboard profile, DPI stages, Current setup, Firmware, Add a stage, Remove the last stage, Effect, Colour, Second colour, Speed, Brightness, Auto sleep, Diagnostics, Consolas, Device, Wlmouse, WLmouse, Arial, Pulse.Pages.MousePage, Left, Horizontal, True, View_Checked, Collapsed, Wrap, From, Input_Changed, Top, Swap_Click, Swap, To, Result, Bold, Copy_Click, Summary, Center, Your aim in every game

## Keyboard

**Old place:** Gear ▸ Keyboard  
**New place:** Gear ▸ Keyboard: flat map lights up as you type, one big number (repeat delay).

| Control | Kind | Code | Tested |
|---|---|---|---|
| Try again | button | `(built in code, KeyboardPage.cs)` | not yet |
| Put back how it was before Vanta | button | `(built in code, KeyboardPage.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Keyboard, Faster key repeat, Presets, Your own, Delay before repeating, Time between repeats, Try it, What it does and doesn't do, Key repeat put back

## Controller

**Old place:** Gear ▸ Controller  
**New place:** Gear ▸ Controller: kept as it is, with its button picture for remapping (your call), restyled around it.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Get ViGEmBus | button | `(built in code, ControllerPage.cs)` | not yet |
| + | button | `(built in code, ControllerPage.cs)` | not yet |
| Unlink | button | `(built in code, ControllerPage.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Controller, Play as an Xbox controller, Hide the real controller from games, Warn me when the battery is low, Your controllers, Get HidHide, Check again, Left stick, Right stick, Cross, Circle, Square, Triangle, Up, Down, Left, Right, Touchpad, Bluetooth, Not an Xbox controller yet, Seen as it is, Profile, New profile, Delete, Games, Sticks and triggers, Left stick deadzone, Right stick deadzone, Anti-deadzone, Response curve, Straight, Trigger deadzone, Invert right stick up and down, Press is Back, Moves the mouse, Off, Mouse speed, Lightbar and rumble, Lightbar shows the battery, Rumble, Mute, A button, B button, X button, Y button, Left stick press, Right stick press, Share, View, Options, Menu, Xbox button, Share button, D-pad up, D-pad down, D-pad left, D-pad right, Fn left, Fn right, Left paddle, Right paddle, Back, Start, Guide, None, Buttons, Put every button back, DualSense Edge: Fn buttons and back paddles, Pick a button, Put back

## Crosshair

**Old place:** Gear ▸ Crosshair  
**New place:** Gear ▸ Crosshair: preview over a game scene, sliders and colours beside it; library and code below.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Clear | button | `(built in code, CrosshairPage.Library.cs)` | not yet |
| Use this one | button | `(built in code, CrosshairPage.Library.cs)` | not yet |
| What you use it for | dropdown | `(built in code, CrosshairPage.Library.cs)` | not yet |
| EnabledSwitch | switch | `Enabled_Click` | not yet |
| Import | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Copy | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Copy a Vanta share code (keeps every setting, drawn ones too) | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Save this crosshair | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
|  | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Reset | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| \uE711 | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Game | dropdown | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Link | button | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Eraser | toggle | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Mirror (4 ways) | toggle | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Only while playing a game | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Ctrl+Shift+X shows or hides it | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Hide it from clips and screenshots | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Hide while aiming | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Spread when shooting | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Ctrl+Shift+C switches crosshair | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| T-shape (no top line) | control (Switch) | `(built in code, CrosshairPage.xaml.cs)` | not yet |
| Ctrl+S | shortcut | `(built in code, CrosshairPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.CrosshairPage, Scroll, Auto, Disabled, Crosshair, Left, Wrap, Right, Top, Horizontal, Center, Show crosshair, Enabled_Click, Columns, Crosshair library, Click to use · ☆ to rate · ⇄ to compare, Search crosshairs: name, color, what it's for, All, Yours, Remove from compare, Compare, Use this crosshair, Setting, Off, On screen now, Shows when you play a game, Hidden (Ctrl+Shift+X), Preview, Dark, Bright, Busy, Real size, Zoom 3×, Crosshair code, My crosshairs, Double-click to rename, Delete, Where and when, Screen, The game's screen, Main screen, Nudge (pixels), While you play, Spread, A crosshair for each game, Remove, Make your own, Build, Draw, Image, Center dot, Size, Opacity, Inner lines, Length, Thickness, Gap, Outer lines, Outlines, Ring, Overall size, Rotation, Choose a picture, Choose another picture, Pictures, Choose a crosshair picture, Couldn't use that picture

## Reaction trainer

**Old place:** Gear ▸ Reaction trainer  
**New place:** Gear ▸ Reaction: play area fills the window.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Start (about 5 min) | button | `StartPlan_Click` | not yet |
| Take the Benchmark | button | `Benchmark_Click` | not yet |
| FeelSwitch | switch | `Feel_Changed` | not yet |
| SensBox | input | `-` | not yet |
| DpiBox | input | `-` | not yet |
| Go again | button | `Again_Click` | not yet |
| Esc | shortcut | `(built in code, ReactionPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Peek, Shoot or hold, Crosshair placement, Reaction, Left or right, Don't click on red, Flick, Benchmark, Click to start, Click!, Too early, Wrong side, That was red, Good hold, Missed, Today's training done, Done, Hold the left angle, Hold the right angle, Headshot, Teammate!, Too slow, Stop the plan, Train again, Elite, Very fast, Fast, Average, A bit slow, Slow today, You, without the PC delay, Pulse.Pages.ReactionPage, True, Auto, Disabled, Reaction trainer, Left, Horizontal, Today's training, Center, Wrap, StartPlan_Click, Benchmark_Click, Feel_Changed, Move like VALORANT, Sensitivity, FeelBox_KeyDown, DPI, Arena, Hand, Arena_MouseDown, Glow, False, Sides, Collapsed, Field, Bold, Top, You, Best, Consistency, Mistakes, Level reached, Enemies hit, Headshots, Crosshair off by, Again_Click, How you compare, Right, PopChart_SizeChanged, Your progress, Chart

## Aim tracker

**Old place:** Gear ▸ (Aim, from search)  
**New place:** Gear ▸ Aim.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Copy value | button | `(built in code, AimPage.cs)` | not yet |
| Show playlists | button | `(built in code, AimPage.cs)` | not yet |
| Pick KovaaK's stats folder | button | `(built in code, AimPage.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Every day, Aim training, Coach, Sensitivity, Your progress, Playlists, How top aimers train, Read my mouse in KovaaK's, Accuracy, Shake while tracking, Stalls a second, First move covers, Movements per target, Flicks past the target, Pause before clicking, Wait before moving, Not played lately, Your aim types, last 30 days, Fix a weakness, Show fewer, KovaaK's, Aim Lab, Now, Worst, Best, Change, KovaaK's stats folder, inside FPSAimTrainer, Test yourself, Before you play, Copy code, Copy name, Your warm-up, Use as warm-up

## Macros

**Old place:** Gear ▸ Macros  
**New place:** Gear ▸ Macros: trigger shown large with the 3 steps beside it; ban warning kept.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Turn on | button | `Arm_Click` | not yet |
| Clicker | button | `NewClicker_Click` | not yet |
| Key sequence | button | `NewSequence_Click` | not yet |
| Logitech script | button | `NewScript_Click` | not yet |
| Import .lua file | button | `ImportLua_Click` | not yet |
| NotifySwitch | switch | `Option_Click` | not yet |
| TraySwitch | switch | `Option_Click` | not yet |
| StartupSwitch | switch | `Startup_Click` | not yet |
| AutoSwitch | switch | `Option_Click` | not yet |
| AntiCheatSwitch | switch | `AntiCheat_Click` | not yet |
| ShooterMoveSwitch | switch | `ShooterMove_Click` | not yet |
| Back to the simple view | button | `(built in code, MacrosPage.xaml.cs)` | not yet |
| Click to change, move or remove | button | `(built in code, MacrosPage.xaml.cs)` | not yet |
| Edit step by step | button | `(built in code, MacrosPage.xaml.cs)` | not yet |
| Play my rhythm at the speed above (instead of its own) | control (SwitchRow) | `(built in code, MacrosPage.xaml.cs)` | not yet |
| Also record mouse buttons and scrolling | control (SwitchRow) | `(built in code, MacrosPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Pulse.Pages.MacrosPage, True, Scroller, Auto, Disabled, Macros, Left, Wrap, Horizontal, Center, Macros off, Collapsed, Right, Bold, Arm_Click, Top, Your macros, Pick_Changed, New, NewClicker_Click, NewSequence_Click, NewScript_Click, ImportLua_Click, Editor, Settings, Stop key, Show a notice when macros turn on or off, Option_Click, Keep macros running when you close Vanta, Start Vanta with Windows, Startup_Click, Turn macros on when Vanta opens, Allow in games with anti-cheat, AntiCheat_Click, ShooterMove_Click, running, clicks per second, Macro running, Macros on, Turn off, Macros paused, Vanta starts with Windows for macros, Vanta no longer starts with Windows for macros, Macros off while an anti-cheat runs, Pick a Logitech script, Lua scripts, All files, Name, Macro, On, Duplicate, Delete, Script, How it clicks, What it does, Start it with, Ctrl, Shift, Alt, How it plays, Repeat while holding, Toggle, No repeat, Play it, Wait, When I press, Vanta presses, Change key, Move left, Move right, Remove, As fast as the game allows, Normal, Slow, Speed, Once each press, Again and again while held, Press to start, press to stop, Plays, Fast, Instant, Works in, Timing, Exact, Light variation, Human, Loose, Pressing again, Starts it over, Stops it, Hold keys for a full frame, Anywhere, Only my game, Only one program, Pick the window, Pulse, Vanta, Delete macro, Pattern, Steady, Butterfly, Jitter, My rhythm, Natural, Button, Left click, Right click, Test pad, Record my rhythm (5 s), Last 3 seconds, Best, Steadiness, Rhythm saved, Key press, Press and let go of a key, Key down, Hold a key until a Key up, Key up, Let go of a held key, Mouse click, Click a mouse button, Mouse button down, Hold a button until a Mouse button up, Mouse button up, Let go of a held button, Delay, Wait before the next action, Type text, Types a word or message, Move mouse by, Moves the pointer a set distance, Move mouse to, Moves the pointer to a spot on screen, Scroll, Scrolls the wheel up or down, Stop recording, Record more, Record, Clear, Remove every action of this macro?, Delays, As I press them, Fixed, None, No actions yet, Middle mouse, Mouse 4, Mouse 5, Press, Hold down, Let go of, Click, Type, Text to type, Move mouse, Insert an action after this, Move up, Move down, Copy this step, Paste a Logitech G Hub script here, Example: auto clicker, Example: Roblox auto-farm, Example: G-key combo, G-keys, Where it works, Log, Replace your script with the example?, MOUSE_BUTTON_PRESSED, G_PRESSED, Click to set, Click, then press a key or mouse button, Click, then press a key

## Settings

**Old place:** Settings (gear button)  
**New place:** Settings: plain, no hero; gains Privacy (play history switches) and the moved Undo & restore app settings.

| Control | Kind | Code | Tested |
|---|---|---|---|
| Check now | button | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Run setup again | button | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Open Undo & restore | button | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Start in the tray | control (SwitchRow) | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Start Vanta with Windows | control (SwitchRow) | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Show Vanta in the Start menu | control (SwitchRow) | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Open without the admin prompt | control (SwitchRow) | `(built in code, SettingsPage.xaml.cs)` | not yet |
| Check for updates automatically | control (SwitchRow) | `(built in code, SettingsPage.xaml.cs)` | not yet |

**Also on this page** (switches, choices, headings and labels the page builds in code):

Startup, Opens without the admin prompt, Asks for admin rights again, Updates, Match Windows, Language, Theme, On, Follow Windows, Off, Animations, Setup, Backup and undo, Pulse.Pages.SettingsPage, Auto, Settings, Disabled, Root, Left
