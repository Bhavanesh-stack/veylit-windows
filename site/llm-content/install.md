# How to install Veylit on a Mac

Veylit installs from a DMG download or with Homebrew, on macOS 14 Sonoma or later (Apple silicon or Intel).

## Download

- DMG: https://github.com/code-savan/veylit/releases/latest/download/Veylit.dmg
- Homebrew: `brew install --cask code-savan/tap/veylit`
- After installing, Veylit updates itself.

## First launch: the "Open Anyway" step

Veylit is open source and self-signed rather than registered with Apple's paid developer programme, so macOS can't check it and asks you to confirm once.

1. Open Veylit. When macOS shows its warning, click Done.
2. Go to System Settings › Privacy & Security.
3. Click Open Anyway.

You only do this once. Installing with Homebrew skips this step.

Apple notarization, which would remove the warning, costs $99 a year. Veylit is raising $300 for three years of notarized releases: https://selar.com/showlove/veylit?currency=USD

Source: https://www.tryveylit.com/ (hero, support section and FAQ) and https://www.tryveylit.com/llms.txt
