# Development

CopyBuffalo is a Windows x64 WPF app targeting .NET 10. Application code and XAML live in the repository root. `tools/ocr/` builds the Rust OCR worker; `packaging/` builds and checks installers.

The public product and installer names are CopyBuffalo. Keep the internal `ArkCopyBuffer` project/assembly/executable, installer identity and mutexes, registry/data paths, clipboard formats and encryption identifiers stable for compatibility. Version 0.2.4 renames the public installer assets to `CopyBuffalo-Setup.exe` and `CopyBuffalo-Full-Setup.exe.part1` / `.part2`; older clients require one manual upgrade because their updater expects the previous asset name.

CopyBuffalo's original code uses the MIT license in the root `LICENSE`, which is included in published app files, installers and prepared GitHub assets. Third-party components keep their own licenses. FFmpeg is a separate GPLv3 executable; public redistributions must also provide its complete corresponding source and enabled-library sources as required by the GPL, as described in `packaging/THIRD-PARTY-NOTICES.txt`.

## Build

Use Windows and a .NET 10 SDK. A normal development build does not require the OCR bundle:

```powershell
dotnet build -c Debug
```

For a distributable build, first create the OCR bundle, then publish:

```powershell
pwsh -NoProfile -File tools/ocr/Build-Ocr.ps1
dotnet publish -c Release
```

The OCR build downloads pinned sources and models and requires the Rust toolchain and Windows C++ build tools. See [OCR](ocr.md). Release publishing produces a self-contained x64 build in `publish/`; no system .NET runtime is needed on the destination computer. Publishing refuses an incomplete OCR bundle.

## Checks

Rapid clipboard capture uses a single `OleGetClipboard` attempt, detached format snapshots, and asynchronous retries at 5 ms while the sequence stays current. Avoid WPF's blocking `Clipboard.GetDataObject` retry loop or holding `OpenClipboard` across delayed OLE rendering. All supported item kinds use one processing queue. Synthetic regression checks cover mixed bursts, common-prefix URLs, formatting, sequence changes, privacy exclusions, and encrypted save/reload.

```powershell
.\publish\ArkCopyBuffer.exe --selftest
.\publish\ArkCopyBuffer.exe --selftest .tmp\checks-en en
.\publish\ArkCopyBuffer.exe --selftest .tmp\checks-ru ru
.\publish\ArkCopyBuffer.exe --localization-selftest .tmp\locale-en en
.\publish\ArkCopyBuffer.exe --localization-selftest .tmp\locale-ru ru
pwsh -NoProfile -File packaging/Test-Updater.ps1 -App .\publish\ArkCopyBuffer.exe
```

Self-tests write a log under `%LOCALAPPDATA%\ArkCopyBuffer\selftest.log` and use synthetic fixtures. Run them outside an active gaming session: some checks exercise native window lifecycle and rendering. To run them while the desktop is in use, start the app through `tools/Run-Hidden.ps1 -Station -Exe <exe> -Arguments '--selftest <dir>'`: it gives the process its own window station and desktop, so its windows, focus changes and clipboard writes never reach yours. Do not use real clipboard history as test data.

`--pin-selftest <dir>` runs only the image pin's synthetic checks (crop math, hit test, click-through, wheel) and is safe on a hidden station. `--pin-livetest <dir>` is the only test of the image pin's drag-out, edge resize, Alt-crop, menu, click-through and leave animation, because the OS move and size loops need real input. It drives the real mouse and Alt key for about 15 s over a synthetic panel (it skips the single-instance lock, so it runs beside the installed app) and writes `pin-livetest.log` with a step trace. It cannot run on a hidden station and must never run while someone is using the desktop. A self-watchdog releases the mouse and Alt and exits after 45 s if an OS loop hangs.

The optional directory and language arguments isolate self-test output and select the language before application resources load. Localization checks render the panel, settings, editor, and merge window offscreen and verify all six catalogs, placeholders and format specifiers, language selection, and synthetic history. They do not show windows or use the real clipboard.

After packaging, `packaging/Test-Distribution.ps1` checks the staged bundle without relying on system .NET or FFmpeg. Some distribution checks exercise local AI; check available GPU memory before running them alongside other GPU work.

## Installers

`packaging/Build-Distribution.ps1` requires .NET 10, Inno Setup 7, a local FFmpeg distribution, and the built OCR bundle. It uses cached tools under `.cache/distribution-tools/` or explicit `-Sdk`, `-Iscc`, and `-FfmpegDir` paths. It does not download these packaging inputs.

```powershell
pwsh -NoProfile -File packaging/Build-Distribution.ps1
pwsh -NoProfile -File packaging/Build-Distribution.ps1 -WithAI
```

Build the optional AI pack independently with `pwsh -File packaging/Build-AiPack.ps1`. It reads the verified model from `.cache/models/` and the staged CPU/CUDA runtimes and licenses from `.cache/distribution-ai/`. The installer owns `%LOCALAPPDATA%\ArkCopyBuffer\ai` and has a separate uninstall entry. Old bundled installations and explicit registry overrides remain supported.

## Release and update contract

1. Set `Version` in `ArkCopyBuffer.csproj`, update `packaging/ReleaseNotes.md` and commit all intended files including `phone/`. The installer and Android version come from this project. Start with a clean checkout and the preceding stable tag available locally.
2. Run `pwsh -NoProfile -File packaging/Build-Release.ps1`. It creates an isolated Windows station, builds a Git archive of HEAD and prepares the Windows installer, signed Android APK, guides, license, manifest, checksums and source patch in `.tmp/release-v<Version>-<first eight commit digits>/dist/github/`. Use a fresh `-WorkRoot` for a retry. `elapsed-seconds.json` shows cumulative times plus the installer duration. The installer compresses a separate copy of the hashed inputs while the Android build and Windows tests run. No network publication occurs. Do not upload intermediate output.
3. Review `release-notes.md`, `validation.json` and `PASS.txt` in the work root. Rerun `pwsh -File packaging/Publish-Release.ps1` to verify the local artifacts. Pass the same `-WorkRoot` if overridden. Only with release approval, add `-Draft` to push main and the tag atomically, create or resume a draft, and check the GitHub asset digests. Use `-Publish` to verify the draft and make it Latest. The publisher checks the public listing and anonymous Windows and Android download links. Never reuse a version or overwrite a conflicting upload.

The full suite runs once on the packaged Windows binary with system tools removed from PATH. Localized UI, catalog, font and symbol tests cover all seven languages. Independent gates cover clipboard and history, FFmpeg, OCR, the updater helper, Android pairing and APK identity. Applying the generated source patch to the previous tag must reproduce the release Git tree. Windows updates download **CopyBuffalo-Setup.exe**. The Git patch is for source users.

The phone build uses JDK 21 on PATH, Android SDK 35 with build-tools 35.0.0 and a populated offline Gradle cache. Set `ANDROID_HOME` and `GRADLE_USER_HOME` to override the local defaults. The JVM probe uses the Kotlin 2.1.0 and org.json 20240303 jars in that cache. The release key lives outside Git under `%LOCALAPPDATA%\CopyBuffaloSigning`. Keep a secure, recoverable offline backup of the PKCS12 keystore and its password. The password file is protected by the signing Windows account. The tracked certificate fingerprint prevents accidental key changes. Never commit private keys or passwords.

When the AI model or runtime changes, assign a separate tag in `packaging/AiModel.psd1`, update the links and run `Build-AiPack.ps1` to check and package those inputs. Publish the AI installer, checksums and pinned GGUF to that tag with `--latest=false`. Ordinary patches reuse the existing AI pack.

`AppUpdater.cs` accepts stable releases from this repository only. It verifies the core installer's size and GitHub SHA-256 on download and again before installation. The app checks at startup and every 15 minutes; automatic updates default to on. Installation waits for 30 seconds with the panel hidden and no pending capture, editor, selection, drag, or processing work. The app saves history before exiting, then a hidden helper runs Inno Setup and restarts it.

`/UPDATE=1` preserves shortcuts, autostart, user data, and the optional `ai/` directory. A failed history save keeps the app open. An installer failure records `%LOCALAPPDATA%\ArkCopyBuffer\updates\install-error.txt` and stops automatic retries until manual action. Trust comes from GitHub HTTPS and its digest; there is no independent release-key signature. Version 0.1.0 needs one manual installation to gain the updater.

Validation for v0.2.0 included 489 synthetic checks, distribution dependency checks, helper failure/tamper checks, and an isolated end-to-end download/install/restart with exact history/settings comparisons. That does not cover every physical PC or interrupted power supply.

## UI conventions

English is the default. Settings → General offers English, Russian, Simplified Chinese, Traditional Chinese, Cantonese, Japanese, and Hindi; the saved `Language` preference applies on restart. `Strings.resx` is English and `Strings.ru.resx` is Russian. `UiText.T` resolves a source string; `UiText.F` formats a translated `FormattableString`; XAML uses `Loc`. Keys are `S` plus the first 16 uppercase SHA-256 hex characters of the source after normalizing line endings to LF. Keep every resource catalog and its format arguments in sync. Bundled Noto CJK and Plex Devanagari faces provide script coverage without Windows font-pack installation. User content, stored group names, OCR character tables, and model examples are not UI translations.

Use the shared `TextFont` / `MonoFont` resources; see [Typography](typography.md). Side menus and previews use `SidePlacements` to respect monitor work areas and DPI. Keep window activation and clipboard writes out of background work.

Generated bundles, caches, local agent notes, and research artifacts are excluded from Git. Documentation screenshots are offscreen renders of real WPF controls with synthetic content; they do not read the user's history or capture their desktop.

Moment Player skins never paste the player's timeline picture onto the interface (it reads as cheap). Each skin has its own edge instead, redrawn from its motif in `SkinEdges.cs` (`Skin.Edges`): ice shards for Cryosphere, glowing cracks for Lava, leaded glass for Stained Glass, wave crests for Ocean and so on. It is a seamless 512 px tile, baked on first wear (Prism, the slowest, about 0.7 s), and the `SkinEdge` radial mask keeps it strongest at the panel's sides and corners. Footer hints sit on it in the corners, so `EdgeCanvas.Bake` dims any highlight brighter than that skin's text still reads on: WCAG AA: text 4.5:1, accent icons 3:1 (main text on entry cards still keeps 7:1). `Skin.SelfTest` checks the same thing over 4×4 px patches, lists every unreadable skin at once, and fails if any theme brush other than `SkinTexture` and `SkinLive` is an image.

Legendary skins and the secret Quasar timeline (tier X, `trophy` in the save: the arcade's Quasar phase 3 reward) add a living edge: a second tile (`Skin.Lives`, `SkinLive`) drawn over the edge that drifts by whole tiles, so the loop has no seam, and some of them also breathe in opacity (`RefreshLiveEdge`). It runs at 12 frames/s, only while the panel is visible and window animation is on, because each frame redraws the whole layered window. The edge under a living layer keeps a third of its brightness headroom (`EdgeCanvas` limit at 65%), and the live tile is limited against the edge's brightest pixel, so the two stacked still meet WCAG AA. The self-test adds both layers' brightest 4×4 patches. A skin not yet owned is a closed shell in the picker: a dark plate in its rarity colour with a «?», no preview, no name (also for screen readers).

The skin frame (`ShardFrame`, switch **Skin frame** on the view page under the skin tiles, registry `VfxShards`) lines the outside of the panel with plates in the vfx window. The plates and their physics are the same for every skin; only the drawing changes: `DrawPiece` draws each player skin's motif in its flame colours (deep, glow, hot), and the Windows theme, Obsidian and every corner plate keep the stone shards. Pieces are vector drawings made once per plate, so a resting frame costs nothing. The self-test renders all 17 frames into `skin-frames.png`, checks that they differ pairwise and stay outside the panel within 20 DIP of its edge.

The Symbols tab finds kana, kanji, hanzi and hangul by Latin reading (`ki` → き, キ, 木, 키). The readings come from two baked tables in `Assets/Cjk`: `kanji.tsv` from KANJIDIC2 (CC BY-SA 4.0) and `hanzi.tsv` from Unihan (Unicode License V3). `tools/Bake-Cjk.ps1` checks cached archives in `.cache/cjk` against pinned SHA-256 hashes and fetches missing or mismatched sources over HTTPS. It verifies each download before replacing the cache or rebuilding the tables, frequent-hanzi list and licences. Use `-Offline` for a verified cache. KANJIDIC2 changes daily. For a new bake, independently verify the new digests and update the pins and versions in the script and `Assets/Cjk/README.md`. The two licences ship as separate files in `licenses\`; do not merge the tables. `Cjk.cs` holds the romaji, kana and hangul rules and the lookups. Kana-to-kanji words (`tsukurimasu` → 作ります) come from the Windows `TextConversionGenerator` through `JapaneseConverter.cs`, off the UI thread; with no Japanese converter the tab shows kana and single kanji only. `SymbolsChecks.cs` covers all of it in `--selftest`. On the hidden window station of `tools/Run-Hidden.ps1 -Station` the converter does not answer, so the checks substitute its known answer and say so in the log.
