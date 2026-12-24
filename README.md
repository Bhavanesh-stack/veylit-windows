<p align="center">
  <img src="assets/AppIcon.png" width="84" alt="Veylit Windows icon" />
</p>

<h1 align="center">Veylit Windows</h1>

<p align="center">
  A lightweight, native <b>Dynamic Island</b> for Windows 11 built with C# (.NET 8), WPF, and WinRT.<br/>
  Inspired by <a href="https://github.com/code-savan/veylit">code-savan/veylit</a>, redesigned from the ground up for Windows laptops.
</p>

---

## Screenshots

| Compact (Idle) | Peek (Hover) |
| :---: | :---: |
| <img src="assets/ui-compact.png" alt="Compact pill" /> | <img src="assets/ui-peek.png" alt="Peek pill" /> |

| Tasks | Links |
| :---: | :---: |
| <img src="assets/ui-tasks.png" width="420" alt="Tasks tab" /> | <img src="assets/ui-links.png" width="420" alt="Links tab" /> |

| Eye Grid | Focus Timer |
| :---: | :---: |
| <img src="assets/ui-eye-grid.png" width="420" alt="Eye Grid tab" /> | <img src="assets/ui-focus.png" width="420" alt="Focus tab" /> |

---

## What It Does

- **Sits at the top of your screen:** Shows a small pill with a hand-drawn mascot face and how many tasks you have left.
- **Auto-hides to save space:** After 3 seconds of rest, it tucks up into a thin glowing line at the top edge so it never blocks browser tabs or window title bars. Touching or hovering the top edge slides it back down.
- **4 simple tabs when you tap or click it:**
  - **Tasks:** Quick daily checklist with `+ Add task...`, progress count, and an `Aa` button to switch between clean text and handwriting font.
  - **Links:** Save your go-to websites or drop files (`Ctrl+V` works too) for one-click opening.
  - **Eye Grid:** Monthly calendar where each day turns into a colored mood face when you click it or finish a task. Tracks your real streak automatically.
  - **Focus:** 25-minute countdown timer with a play/pause button and progress bar.
- **Reacts to your laptop:** Volume and brightness keys make the mascot blink, look surprised, squint, or get sleepy—no noisy slider bars needed. You can also scroll your mouse wheel over the small pill to change volume.
- **Drag to move:** Hold left-click on the pill and drag left or right to place it anywhere along the top edge.
- **Hides in fullscreen:** Automatically hides when you watch fullscreen videos or play games, and comes back when you exit.
- **Privacy mode (`Ctrl+Shift+H`):** Mutes your microphone and hides the island from screen shares and recordings in one click.
- **5 neon colors:** Click the small colored dot in the top-right corner to switch between Cyan, Mint, Purple, Amber, and Coral.
- **Unlockable eye styles:** Switch between Ink, Minimal, and Sharingan eyes from the tray icon or Eye Grid footer.

---

## Controls & Shortcuts

- **Tap or click the pill:** Open the full card
- **Hover the top edge:** Slide the pill down from auto-hide
- **Scroll wheel on small pill:** Turn volume up or down
- **`Ctrl + Shift + V`:** Open or hide the island from any app *(can be changed to `Alt + Space` or `Ctrl + Alt + Space` in the tray menu)*
- **`Ctrl + Shift + H`:** Mute mic + hide from screen share
- **`Esc` or click outside:** Close the card
- **System tray icon (right-click):** Toggle Island, Auto-Hide, Reset Position, Summon Hotkey, Eye Pack, Unlock All Packs, Exit

---

## Fast & Light on Your Laptop

- **Zero idle CPU:** Animations stop completely as soon as the pill settles.
- **Low memory:** Uses ~17 MB private memory and skips heavy blur effects so it runs smoothly on 8 GB RAM and Intel UHD graphics.
- **Click-through:** The transparent area around the pill lets every click pass straight through to the app behind it.
- **Local save file:** Settings and Eye Grid history are saved on your PC at `%LocalAppData%\VeylitWindows\data.json`.

---

## What Changed From the Original Mac Repo

The original `code-savan/veylit` repo is a Swift/SwiftUI app built only for macOS. This repo replaces the Mac app with a native Windows 11 version:

- Rebuilt the entire app in **C# (.NET 8)**, **WPF**, and **Win32/WinRT** instead of Swift/AppKit.
- Replaced macOS glass blur with a fast matte `#0B0C0E` surface, cached noise texture, and clipped neon glow so integrated GPUs stay fast.
- Added the **8-expression hand-drawn mascot**, **unlockable Eye Packs**, **interactive Eye Grid calendar**, **handwriting font toggle**, **Edge-Peek auto-hide**, and **Win32 fullscreen + global hotkey** support.
- Removed all macOS-only folders (`src/`, `site/`, `scripts/`, `tests/`, `third_party/`, and DMG assets) to keep the folder clean and small.

---

## How to Build & Run

Requires **.NET 8 SDK** on Windows 10 or Windows 11:

```powershell
dotnet build Veylit.csproj -c Release
.\bin\Release\net8.0-windows10.0.22621.0\Veylit.exe
```

---

## License

MIT — see [LICENSE](LICENSE).
