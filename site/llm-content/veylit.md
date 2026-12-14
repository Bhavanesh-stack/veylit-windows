# Veylit: free, open-source Dynamic Island for Mac

Veylit is a free, open-source Dynamic Island for the Mac. It turns the notch at the top of the screen into a live island that shows what's playing, your next meeting, AirPods battery, clipboard history, a focus timer and files, and it can send files to Windows PCs with Drop.

## Key facts

- Price: free. No trial, no subscription, no account, no ads.
- License: MIT. All source code is on GitHub: https://github.com/code-savan/veylit
- Requirements: macOS 14 Sonoma or later, on Apple silicon or Intel Macs.
- Download size: about 5 MB.
- Built with native Swift and SwiftUI, with no web views. Uses close to 0% CPU at rest.
- On a MacBook with a notch, the island wraps around the camera. On Macs without a notch, Veylit draws a matching island at the top centre of the screen.
- The island has three states: compact, peek (grows briefly to show something new) and expanded (a card with tabs, opened by hover or click).
- Updates itself: it checks GitHub once a day, verifies each download with the project's Ed25519 key, and installs on restart.
- Privacy: it hides titles, notes and alerts automatically while the screen is shared or mirrored. The app sends an anonymous daily count (random ID, app and macOS version), which can be turned off in Settings › About.
- Made by Code Savan (https://x.com/iamcodesavan).

## Features

- Now Playing: album artwork with the source app's icon (Spotify, Music, browsers and others), a live waveform tinted to the artwork, scrubbing, volume and an output picker. Two-finger swipe on the island skips tracks.
- Today: the next calendar meeting with a countdown and a one-click Join button for Zoom, Google Meet, Microsoft Teams and Webex; alarms; the latest alert; live activities mirrored from an iPhone.
- Drop: sends files from the Mac to Windows 10 and 11 PCs with nothing installed on the PC. See drop-to-windows.md.
- Clipboard history: Control-Option-V opens a panel of everything copied (text, links, colours, images, files). Search, pin and paste with the keyboard. Password-manager items are never saved.
- AirPods and Bluetooth: left, right and case battery when AirPods connect, and every device's battery in one place.
- Lock screen: a glass music player under the clock, tinted by the album artwork.
- Focus: timed sessions with a progress ring in the menu bar.
- Shelf: drop files on the island to keep them handy without moving the originals.
- HUDs: volume, brightness and charging shown in the island.
- Styles: Notch (black, flush), Liquid Glass, and Floating.

## Compared with other notch apps

Veylit does the same kind of job as Alcove, NotchNook and boring.notch: Now Playing controls, HUDs, a file shelf and lock screen widgets in the notch. The difference is that Veylit is completely free and open source under the MIT license, and it adds Drop for sending files to Windows PCs.

Source: https://www.tryveylit.com/ (page text, FAQ and JSON-LD) and https://www.tryveylit.com/llms-full.txt
