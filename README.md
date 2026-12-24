# Veylit Windows (`veylit-windows`)

A native Windows 11 Dynamic Island built with **C# (.NET 8), WPF, WinRT (`net8.0-windows10.0.22621.0`), and Win32 interop**, inspired by the design, UX, and state machine of [code-savan/veylit](https://github.com/code-savan/veylit) (preserved in `src/`, `docs/`, and `assets/` as the macOS Swift reference).

Built specifically for low-overhead everyday use on 8 GB RAM / Intel UHD integrated graphics laptops: **~0% idle CPU**, **~17 MB private working set**, no WPF `BlurEffect` or `DropShadowEffect`, and no background polling loops.

---

## What Was Built & Changed from the Cloned Reference

Compared to the upstream macOS Swift/AppKit/SwiftUI codebase (`src/*.swift`), `veylit-windows` implements a clean native Windows 11 MVVM architecture from scratch:

| Area | Upstream macOS (`src/`) | Windows 11 Implementation (`veylit-windows`) |
|---|---|---|
| **Window & Hit-Testing** | `NSPanel` (`Island.swift`) | Fixed `540x240` transparent, borderless, topmost `MainWindow` (`Views/MainWindow.xaml`) with `WS_EX_TOOLWINDOW` (excluded from `Alt+Tab`) and per-pixel alpha click-through outside the inner pill (`Interop/NativeMethods.cs`). |
| **Spring Physics** | SwiftUI `Animation.spring` (`Design.swift`) | Custom 4-channel damped harmonic oscillator (`Width`, `Height`, `CornerRadius`, `OffsetY`) driven by `CompositionTarget.Rendering` in `Services/SpringAnimator.cs` that **unsubscribes immediately** when settled. |
| **Surface & Aesthetics** | macOS `Liquid Glass` / `NSVisualEffectView` | Matte `#0B0C0E` surface with a frozen, tiled `128x128` monochrome noise `WriteableBitmap` (`Services/GrainOverlayService.cs`), dynamic 5-color neon bottom-edge glow clipped to exact corner radius (`RectangleGeometry`), and custom slim `4px` dark `ScrollBar` (`App.xaml`). |
| **Hand-Drawn Mascot** | — *(New for Windows)* | Vector `MascotFace` control (`Controls/MascotFace.xaml`) with **8 expressions** (`Idle`, `Peek` with cursor-tracking pupils, `TaskDone`, `DeepWork`, `Proud`, `Blink`, `Surprised`, `Sleepy`) and **3 unlockable Eye Packs** (`HandDrawnInk`, `MinimalGeometric`, `SharinganFocus`). |
| **Hardware Reactions** | MediaRemote / DisplayServices (`Engines.swift`) | Event-driven Core Audio (`IAudioEndpointVolume` via COM interop) + WMI laptop brightness (`WmiMonitorBrightnessEvent`) in `Services/SystemHardwareMonitor.cs` triggering expressive mascot reactions + bottom glow pulses (no numeric HUD bar) and mouse-wheel volume control over the pill. |
| **Expanded Card Tabs** | SwiftUI cards (`Cards.swift`) | 4 single-active-tab `DataTemplate` views (`440x210`): **Tasks** (checklist, `+ Add task...`, `Aa` handwriting font toggle), **Links** (drag-and-drop file/URL + `Ctrl+V` vault), **Eye Grid** (interactive real monthly calendar with mood tiles, tooltips, month switcher, and live streak calculation), and **Focus** (`25:00` sprint timer). |
| **Window Ergonomics** | Fullscreen Space detection (`Island.swift`) | **Edge-Peek Auto-Hide** (`5px` glowing top strip after 3s idle), **Horizontal Drag-to-Reposition** along the top edge, and **Automatic Fullscreen Hide** via `SetWinEventHook` (`Services/FullscreenMonitorService.cs`) distinguishing maximized windows (even with auto-hide taskbar) from true fullscreen apps. |
| **Privacy & Shortcuts** | `PrivacyGuard` + Carbon hotkeys | One-click & `Ctrl+Shift+H` **Privacy/Vanish Mode** (300ms wink animation, Core Audio mic mute, and `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)`), plus configurable global **Summon Hotkey** (`Ctrl+Shift+V` default, `Alt+Space`, `Ctrl+Alt+Space`) with automatic fallback. |
| **System Tray & Storage** | `NSStatusBar` + `UserDefaults` | Pure Win32 `Shell_NotifyIconW` tray icon and popup menu (`Services/TrayIconService.cs`, zero WinForms/GDI+ overhead) + JSON persistence at `%LocalAppData%\VeylitWindows\data.json` (`Services/StorageService.cs`). |

---

## Project Structure

```text
veylit-windows/
├── App.xaml / App.xaml.cs               # App startup, dynamic accent theme, custom ScrollBar & ToolTip styles
├── app.manifest                         # Windows 10/11 compatibility manifest
├── Veylit.csproj                        # .NET 8 WPF + WinRT project (excludes upstream src/ reference files)
├── Controls/
│   ├── MascotFace.xaml                  # 8-expression vector mascot & 3 Eye Packs
│   └── MascotFace.xaml.cs               # Expression switching & finite micro-animations
├── Interop/
│   └── NativeMethods.cs                 # Win32 P/Invoke (tool window, display affinity, hotkeys, WinEvent, tray, working set)
├── Models/
│   └── IslandState.cs                   # Modes, tabs, 8 mascot states, Eye Packs, moods, metrics, accent palette
├── Services/
│   ├── FullscreenMonitorService.cs      # Event-driven WinEvent fullscreen app detection
│   ├── GrainOverlayService.cs           # Cached frozen 128x128 monochrome noise tile brush
│   ├── SpringAnimator.cs                # Zero-idle-CPU CompositionTarget.Rendering spring engine
│   ├── StorageService.cs                # %LocalAppData%\VeylitWindows\data.json persistence
│   ├── SystemHardwareMonitor.cs         # Core Audio (render/capture COM) & WMI brightness event listener
│   └── TrayIconService.cs               # Pure Win32 Shell_NotifyIconW tray menu & notifications
├── ViewModels/
│   ├── MainViewModel.cs                 # Priority mascot state machine, calendar, tasks, links, focus, settings
│   └── ObservableObject.cs              # INotifyPropertyChanged base & RelayCommand
├── Views/
│   ├── MainWindow.xaml                  # Fixed 540x240 island UI & tab DataTemplates
│   └── MainWindow.xaml.cs               # Drag-to-reposition, global hotkeys, Edge-Peek, click-through shell
└── src/, docs/, assets/, ...            # Upstream code-savan/veylit macOS reference files
```

---

## Controls & Shortcuts

- **Hover top edge / pill:** Wakes from `5px` Edge-Peek strip into `Peek` (`240x40`) with cursor-tracking mascot pupils. Quick accidental hover (`< 250ms`) flashes `Surprised`.
- **Left-click pill:** Expands to `440x210` card (`Tasks`, `Links`, `Eye Grid`, `Focus`).
- **Left-click + drag (`> 6px`):** Repositions the island horizontally along the top edge (saved across restarts).
- **Mouse wheel over Compact/Peek pill:** Adjusts system master volume directly.
- **`Ctrl + Shift + V`** *(configurable in tray)*: Summons/expands the island from any app, or tucks it back when already expanded.
- **`Ctrl + Shift + H`**: Toggles Privacy/Vanish mode (mutes default mic + excludes island from screen capture/recordings).
- **`Esc` or click outside:** Collapses the expanded card and restores focus to the previous app.
- **Eye Grid:** Left-click today or past days to cycle mood tiles (`Happy` → `Calm` → `Focused` → `Wink` → `Tired` → `Empty`); right-click to clear.

---

## Build & Run

Requires the **.NET 8 Desktop SDK** (`8.0.x`) on Windows 10/11:

```powershell
dotnet build Veylit.csproj -c Release
.\bin\Release\net8.0-windows10.0.22621.0\Veylit.exe
```

User preferences and Eye Grid calendar logs are stored locally in:
`%LocalAppData%\VeylitWindows\data.json`

---

## License

MIT — see [LICENSE](LICENSE). Upstream macOS reference by [code-savan/veylit](https://github.com/code-savan/veylit).
