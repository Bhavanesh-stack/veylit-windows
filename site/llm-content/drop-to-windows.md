# Veylit Drop: send files from a Mac to a Windows PC

Veylit Drop sends files from a Mac to a nearby Windows 10 or 11 PC with nothing installed on the PC. You drag a file onto the island, pick the PC, and Windows shows its own Accept button.

## Key facts

- Nothing to install on the PC: Veylit speaks Windows' built-in Nearby sharing protocol (MS-CDP plus the NearShare app layer).
- Works with Windows 10 and Windows 11.
- Works over the local network (Wi-Fi) or Bluetooth.
- Encrypted end to end (ECDH P-256, AES-128-CBC, HMAC-SHA256).
- Other options: an expiring download link with a QR code, and Bluetooth file transfer to paired PCs.

## How to set up the PC

1. On the PC, open Settings › System › Nearby sharing and choose Everyone nearby.
2. Keep the PC on the same Wi-Fi as the Mac, or turn on Bluetooth.

Technical details: https://github.com/code-savan/veylit/blob/main/docs/VEYLIT-DROP.md

Source: https://www.tryveylit.com/ (Drop section and FAQ) and https://www.tryveylit.com/llms-full.txt
