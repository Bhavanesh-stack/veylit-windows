<p align="center">
  <img src="assets/AppIcon.png" width="84" alt="Veylit Windows icon" />
</p>

<h1 align="center">Veylit Windows</h1>

<p align="center">
  A fast, native <b>Dynamic Island</b> for Windows 11 built with C# (.NET 8), WPF, and WinRT.<br/>
  Inspired by <a href="https://github.com/code-savan/veylit">code-savan/veylit</a>, redesigned as a flush MacBook split notch for Windows laptops.
</p>

---

## Screenshots

| Compact (Idle) | Peek (Hover) |
| :---: | :---: |
| <img src="assets/ui-compact.png" alt="Compact notch" /> | <img src="assets/ui-peek.png" alt="Peek notch" /> |

| Split Notch + Tasks | Link Vault |
| :---: | :---: |
| <img src="assets/ui-tasks.png" width="440" alt="Tasks tab" /> | <img src="assets/ui-links.png" width="440" alt="Links tab" /> |

| Eye Grid | Focus Timer | Phone Link |
| :---: | :---: | :---: |
| <img src="assets/ui-eye-grid.png" width="280" alt="Eye Grid tab" /> | <img src="assets/ui-focus.png" width="280" alt="Focus tab" /> | <img src="assets/ui-phone.png" width="280" alt="Phone Link tab" /> |

---

## What It Does

- **Flush MacBook Notch Shell:** Sits flat against the top edge of your screen (`Top = 0`) with smooth concave top corners, solid matte obsidian surfaces, and a floating icon dock underneath when opened.
- **Live Media Player:** Connects directly to Spotify, YouTube, or any Windows media player using WinRT. Shows album art, track name, artist, a 4-bar animated equalizer, click-to-seek timeline bar, and Previous / Play-Pause / Next buttons.
- **Sprite-Sheet Mascot (`assets/face.jpg`):** Automatically slices expressive hand-drawn faces from `assets/face.jpg` with crisp transparent edges. Reacts to tasks, music, volume, brightness, and clicks.
- **Confetti & Smooth Micro-Animations:** Plays a lightweight confetti burst when you finish tasks or focus sessions, with crisp hover/press transitions that stop completely when idle so CPU stays near 0%.
- **5 Views in the Floating Dock:**
  - **Tasks:** Daily checklist with `+ Add task...`, progress count, and an `Aa` handwriting font toggle.
  - **Links:** Save websites or drop files (`Ctrl+V` works too). Automatically fetches real page titles in the background, and lets you right-click any chip to rename its purpose.
  - **Eye Grid:** Real monthly calendar that logs a colorful mascot mood tile whenever you finish a task or click a day, tracking your streak automatically.
  - **Focus:** 25-minute countdown timer with play/pause and progress bar.
  - **Phone:** Shows recent Windows Phone Link notifications and wakes the notch on incoming calls.
- **Google Antigravity Live Bridge:** Listens on `http://127.0.0.1:48912/antigravity/` and watches local Brain Markdown checklists so you can see active agent tools and step progress (e.g. `3/7`) right in the notch.
- **Auto-Hide, Drag & Fullscreen Hide:** Tucks up cleanly when idle, slides down on top-edge hover, drags horizontally along the top edge, and hides automatically during fullscreen videos or games.
- **Local Save & Logs:** Saves tasks, links, settings, and calendar history to `%LocalAppData%\VeylitWindows\data.json` and writes service diagnostics to `%LocalAppData%\VeylitWindows\services.log`.

---

## Controls & Shortcuts

- **Tap or click the notch:** Open the split card and floating bottom dock
- **Hover the top edge:** Wake the notch from Edge-Peek auto-hide
- **Scroll wheel on small notch:** Adjust system volume
- **`Ctrl + Shift + V`:** Open or hide Veylit from any app *(customizable from the tray menu)*
- **`Ctrl + Shift + H`:** Toggle Privacy Mode (mute mic + hide from screen share)
- **`Esc` or click outside:** Close back to the compact notch

---

## Fast & Light on Your Laptop

- **Zero idle CPU:** All springs, timers, and equalizer bars stop completely when settled or paused.
- **No heavy GPU blur:** Uses a crisp solid matte surface (`#FF0B0D12`) and a cached `128x128` noise texture so Intel UHD graphics stay fast on 8 GB RAM.
- **Click-through:** Transparent regions outside the notch and floating dock pass every click straight through to apps underneath.

---

## How to Build & Run

Requires **.NET 8 SDK** on Windows 10 or Windows 11:

```powershell
dotnet build Veylit.csproj -c Release
.\bin\Release\net8.0-windows10.0.22621.0\Veylit.exe
```

### Optional: Enable Live WinRT Phone Link Notifications (Sparse MSIX)

Without package identity, Veylit reads Phone Link alerts from Windows' local notification database. To enable live WinRT `UserNotificationListener` events:

1. Turn on **Developer Mode** in *Windows Settings → System → For developers*.
2. Run:
   ```powershell
   .\Register-SparsePackage.ps1
   ```
3. Restart `Veylit.exe`.

---

## What Changed From the Original Mac Repo

The original [code-savan/veylit](https://github.com/code-savan/veylit) repo is a Swift/SwiftUI app built for macOS. This Windows version:

- Rebuilds the entire app natively in **C# (.NET 8)**, **WPF**, and **Win32/WinRT**.
- Replaces macOS blur with a fast solid matte MacBook notch geometry (`NotchGeometryConverter`) and cached grain overlay.
- Adds the **floating bottom icon dock**, **WinRT Media Player with scrubbing & 4-bar equalizer**, **Phone Link bridge**, **Antigravity Status Bridge**, **`assets/face.jpg` sprite mascot**, **Link Vault title fetcher**, and **real Eye Grid calendar**.

---

## License

MIT — see [LICENSE](LICENSE).
