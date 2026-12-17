**[Download for Windows](https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/v0.2.19/CopyBuffalo-Setup.exe)** · **[Download for Android](https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/v0.2.19/CopyBuffaloPhone.apk)** · [Illustrated setup guide](https://github.com/Arkanoidvfx/CopyBuffalo/blob/v0.2.19/phone/README.md)

## CopyBuffalo Phone is available for Android 8 and newer

Send text or a photo to your Windows clipboard history over your own network. Use **Share → Send to PC**, the app itself or a Quick Settings tile for clipboard text. No account required.

1. Update CopyBuffalo on your PC. Open **Settings → Phone** and scan **Get the Android app** with your phone camera, or download the signed APK above.
2. Open the APK and tap **Install**. If you have the old debug build, uninstall it first.
3. On the PC, turn on receiving. On Android, tap **Scan pairing code** and scan the new private code. Both devices must be on the same private network.
4. Tap **Send a test message** and press **Win+V** on your PC.

Pairing now uses HTTPS and checks the PC certificate. Old pairings need a fresh scan. Windows updates automatically by default. Android updates use the signed APK.

## Windows fixes

- Clipboard history keeps concealed links masked and respects the source app’s cloud-sync restriction. Pasting private text into an editor keeps the saved draft protected.
- Automatic paste cancels when the clipboard changes unexpectedly or the intended window loses focus.
- Restored downloads retain their Windows security zone. Copying a different link with the same label preserves the pinned original.
- Opening the panel after a long pause no longer repeats the first animation frame or skips most of the fade.
- Dictionary refreshes check the source archive hashes before replacing cached data.

For Windows, use **CopyBuffalo-Setup.exe** or the built-in updater. **CopyBuffaloPhone.apk** is optional. The [MiniCPM AI pack](https://github.com/Arkanoidvfx/CopyBuffalo/releases/tag/ai-minicpm5-v1) is unchanged.
