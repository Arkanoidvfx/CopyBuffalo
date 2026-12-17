# CopyBuffalo

Clipboard history for Windows. Copy text, images, and files, then press **Win+V** to find and paste them again.

The software is called **CopyBuffalo**. Existing downloads and internal file/storage names retain `ArkCopyBuffer` for compatibility with installed versions.

**[Download for Windows](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest/download/CopyBuffalo-Setup.exe)** · [All downloads](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest) · [Report a bug](https://github.com/Arkanoidvfx/CopyBuffalo/issues)

Windows 10 (1809+) or Windows 11 · Intel/AMD x64 · English, Russian, Simplified Chinese, Traditional Chinese, Cantonese, Japanese, and Hindi interface.

<img src="docs/images/history.png" width="392" alt="Clipboard panel with sample notes, a command, and a file path">

## Get started

1. Download and run **CopyBuffalo-Setup.exe**. No administrator access is needed; .NET, FFmpeg, and OCR are included.
2. Copy something, then press **Win+V**. Click an entry or select it and press **Enter** to paste.
3. Open the gear for settings, pausing, and clearing the history. The tray menu has them too, with exit. Exiting restores the usual Windows Win+V shortcut.

Updates are **on by default**. They download in the background and install when the panel is closed and pending work has finished. History, settings, and installed AI files are kept.

## Everyday use

- While CopyBuffalo is recording, ordinary **Ctrl+C** and **Ctrl+V** automatically remove trailing spaces, tabs, and line breaks from text. The same cleanup applies when pasting from history. Leading indentation and line breaks inside the text are preserved. Cleaned formatted text pastes as plain text. Marked passwords, whitespace-only selections, and clipboard data with additional file, image, or app-specific formats keep their original contents on the Windows clipboard.
- Search your history, filter by app or content type, and pin items in groups.
- Right-click an entry → **Open history map** to explore retained entries by day, preview them, and copy them. The map shares the panel's image selection: Alt+click, Shift+click and Shift+wheel mark images, right-click opens the entry menu, Ctrl+C copies all marked images, Ctrl+Enter pastes them, Del and Ctrl+P work as in the panel, and **Selected only** gathers the marks together. [History Map guide](docs/history-map.md).
- Use the pencil or **F2** to edit a saved text entry. Use the save button to finish or the copy button to save and copy the whole entry. In **Settings → Entries**, enable **Hold a row to edit** to use a long press in place of the pencil.
- Hover over or select an image and press **F11**, or choose **Full screen** from its menu. F11 works before the hover preview appears. Press **Esc** to return to the panel.
- While an image's hover preview is open, drag it out of the panel to pin it on screen. The pin stays on top and never takes focus: drag it to move it, drag an edge or scroll the wheel over it to resize it. Hold **Alt** and drag an edge to crop or uncrop it at the same scale (orange frame). Hover shows a close button in its corner; right-click for **Close**, **Opacity** and **Click through**. A click-through pin passes every click to the window behind and hides its close button; hold **Alt** over it to reach its menu again. Closing it sinks it away.
- In the full text editor, press **Ctrl+H** to find and replace every literal match in the current text. **Ctrl+Z** undoes the replacement.
- **Settings → Text replacement** holds profiles. Each one replaces a literal sequence in text you paste from the panel, copy with **Copy** in quick edit, or paste with a plain **Ctrl+V** in another app. Set what to find, the replacement for all other apps, and optional overrides for specific apps: pick a running app from the list, or type part of a window title to target one site in a browser. For example, find `зв`, replace it with `вн`, and give Telegram `ПП`: copying `ЯС42зв0321312` then pastes `ЯС42ПП0321312` in Telegram and `ЯС42вн0321312` everywhere else. Profiles apply from top to bottom. Leave a replacement blank to remove the match. The saved entry never changes.
- While editing a settings field, press **Win+V** and choose a text entry. CopyBuffalo copies it and returns to the same field. Press **Ctrl+V** to paste.
- Under **Settings → View**, adjust panel background and entry text transparency independently or link them.
- **Ctrl+click** or **Ctrl+Enter** to paste text or a folder path in double quotes.
- Extract text from screenshots with local OCR.
- **Alt+click** to start selecting multiple entries. Combine text, fill paths into a command, or queue images and videos for pasting. While images are selected, **Shift** + wheel marks several in a row.
- Right-click an image and choose **Select similar** to bring same-looking screenshots to the top and mark the close ones. On the history map, the rest of the history is dimmed so the matches stand out.
- Point at an entry, hold **Shift** and roll the wheel up or down to collect entries from it. Release **Shift** to paste them all at once.
- Turn folders into ZIP files or extract audio from video.
- Or send text straight from an Android phone over Wi-Fi with the small **CopyBuffalo Phone** companion app ([Android APK](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest/download/CopyBuffaloPhone.apk), [source](phone/), no accounts). In CopyBuffalo open **Settings → Phone**, turn on **Receive text from the phone** and scan the QR code with the app. Then share any text to **CopyBuffalo Phone**, or tap the **Send clipboard to PC** Quick Settings tile. Entries arrive under the source **phone** and land on the clipboard right away. The first time it listens, Windows Firewall asks once; allow it for private networks. The PC uses HTTPS on port 48612. The QR code includes a pairing secret and the PC certificate fingerprint. Remove any old debug version from the phone before installing the signed APK. After upgrading both apps, scan the new code once. Old pairing codes no longer work.
- If Moment Player is installed on this PC, **Settings → General → Moment Player account** shows its account (name and avatar). It is connected to CopyBuffalo as soon as it is found; the switch next to it disconnects it. The link stays on this PC: CopyBuffalo reads only the account id, name and avatar number from the player's profile, never its token, and sends nothing.
- With the account connected, the skins you own in Moment Player come along: every Epic and Legendary timeline skin (Ocean, Pixel, Stained Glass, Plasma, Storm, Lava, Glitch, Aurora, Ritual, Ferrofluid, Solar Wind, Cryosphere, Galaxy, Soul, Prism, plus the secret Quasar) has a tile under **Settings → View → Skin → Skins from Moment Player**. A skin dresses every window, menu and field in its own colours. Each skin also brings its own edge, redrawn for the panel from the skin's motif (Cryosphere's ice shards, Lava's glowing cracks, Stained Glass's leaded panes), and the edge flame takes its palette. Legendary skins also get a living edge that slowly drifts while the panel is open. Turn on **Skin frame** under the skin tiles and pieces in the skin's motif line the outside of the panel (waves for Ocean, spikes for Ferrofluid, seals for Ritual, ice crystals for Cryosphere; shards for the Windows theme and Obsidian). They trail behind when the panel moves and snap back. The secret Quasar timeline skin from the arcade comes over too. Skins you have not got yet are closed shells in their rarity colour, with no preview and no name, and say what is missing. CopyBuffalo reads only the list of owned skins from the player's save on this PC. Disconnect the account and the skin is taken off.
- No Moment Player on this PC, or Windows was reinstalled? **Sign in with Discord** in the same section uses the Discord account connected to your Moment Player profile: your name, avatar and skins come from the Moment server's copy of your save. The sign-in page asks for a 6-digit code, which CopyBuffalo shows and puts on the clipboard (not into history). Only while you are signed in this way does CopyBuffalo contact the Moment server: at sign-in, when General or View settings open (at most every two minutes) and at sign-out. The session is kept in `%LOCALAPPDATA%\ArkCopyBuffer\discord.dat`, encrypted for your Windows account. Disconnecting Discord in Moment Player ends it here too.
- Drag an edge or corner of the panel to resize it. It opens at its normal size again next time.
- Pasting an entry leaves it where it is in the list. Turn off the arrows button next to the pin on the **Clipboard** tab to move pasted entries to the top instead.
- Click the pin next to the gear to keep the panel on screen while you work in other windows; its edge glows while pinned. **Esc** closes it, **Win+V** returns the keyboard to it, and pasting goes to the window you used last.

### Combine text and file paths

Reorder the selected entries, put paths into placeholders, and check the result before copying.

<img src="docs/images/merge.png" width="1000" alt="Text merge window showing two video paths inserted into an FFmpeg command and a result preview">

### Choose when to update

Open **Settings → General** for **Updates**. You can disable automatic updates or check manually. English is the default; choose your interface language on this page and restart the app to apply it. Chinese, Japanese, and Hindi fonts are bundled.

<img src="docs/images/updates.png" width="640" alt="Update settings with automatic updates enabled and the current version installed">

Screenshots use sample data, rendered from the app's own controls.

## Optional local AI

Install CopyBuffalo first. For prompt compression, proofreading, and screenshot translation, run the **[MiniCPM AI installer](https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/ai-minicpm5-v1/CopyBuffalo-AI-Setup.exe)** once. It includes the CPU and NVIDIA runtimes and downloads the verified 1.56 GB MiniCPM5-2B model. The AI pack stays installed across app updates.

For offline installation, place the [model file](https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/ai-minicpm5-v1/MiniCPM5-2B-Q4_K_M.gguf) beside the AI installer before running it. Existing Qwen installations continue to work. Installing the pack selects MiniCPM unless you configured a custom model path.

## Your data

History stays in `%LOCALAPPDATA%\ArkCopyBuffer`, encrypted for your Windows account. Settings are stored separately from the app. OCR and bundled AI run locally; update checks and downloads contact GitHub. Discord sign-in, if you use it, contacts the Moment server.

Text marked sensitive or excluded from history by its source app is kept encrypted and shown as `********`. Hover over its card for two seconds to reveal the value directly in that card; leaving immediately restores the stars. Unmarked text is not guessed to be a password. Ordinary links with only a browser history exclusion stay readable. Explicitly concealed links and text excluded from cloud sync stay masked. The app also protects recognized one-time URLs when their source excludes them from history.

Files restored from history retain their Windows security zone. Older multi-file bundles without zone information are treated as downloads. Formatted copies with the same visible text but different HTML or RTF stay separate.

Clipboard history can contain sensitive information. Pause recording from the tray menu when needed. Encryption does not hide it from other programs running as your Windows user.

For builds, tests, and release packaging, see [Development](docs/development.md).

## License

CopyBuffalo's original source code is available under the [MIT License](LICENSE), allowing commercial use, modification, and redistribution with the copyright and license notice retained. Bundled components retain their own licenses; see [Third-party notices](packaging/THIRD-PARTY-NOTICES.txt).
