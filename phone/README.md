# CopyBuffalo Phone for Android

Send text and photos to your Windows clipboard history over your own network. No account required. The app supports Android 8 and newer, with English and Russian controls.

**[Download the signed Android APK](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest/download/CopyBuffaloPhone.apk)** · [Get CopyBuffalo for Windows](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest/download/CopyBuffalo-Setup.exe)

## Install on your phone

1. On Windows, press **Win+V**, open the gear and choose **Settings → Phone**. Scan **Get the Android app** with your normal phone camera. Or open the APK link above on your phone.
2. Open **CopyBuffaloPhone.apk** in Downloads. If Android asks, allow this browser or file manager to install apps from this source. Return to the installer and tap **Install**, then **Open**. You can turn that permission off again in Android settings. Keep Play Protect enabled.
3. If you used the old debug build with the same package name, remove it first and pair again. For future updates, install the new signed APK over the previous public version. The Windows updater only updates Windows.

## Connect once

1. Connect both devices to the same private network. The PC can use Ethernet.
2. On the PC, enable **Receive text and photos from your phone**. If Windows asks, allow access on private networks. The download code changes to your **Pairing code**.
3. On Android, tap **Scan pairing code** and allow camera access. Point at the new code on your own PC. Keep this code private.
4. When you see **PC connected**, tap **Send a test message**. Press **Win+V** on your PC to find it.

<img src="../docs/images/phone-setup.png" width="260" alt="Android setup with two Windows steps and a scan button"> <img src="../docs/images/phone-connected.png" width="260" alt="Connected screen with clipboard, photo, test and Quick Settings controls">

## Send something

- Select text or one photo in another app. Tap **Share → Send to PC**.
- In CopyBuffalo Phone, tap **Send clipboard text** or **Choose a photo**. Photos must fit the 32 MB transfer limit.
- For one-tap text transfers, tap **Add a Quick Settings tile**. On older Android versions, swipe down twice and use **Edit** to add **Send clipboard to PC**.
- Windows saves incoming items in history. Turn off **Copy received items to the clipboard** to keep the current Windows clipboard unchanged.

## If it doesn't connect

- **No camera?** On Windows, open **Manual setup**. On Android, tap **Enter code manually**. Enter the address, port and 96-character code or paste the full pairing details into the code field. Avoid sharing or syncing the code.
- **PC unreachable?** Wake the PC and check that receiving is on. Guest Wi-Fi, VPNs and firewalls can block local connections. The default port is TCP 48612. Reopen the Phone page and scan again if the PC address changed.
- **Changed or exposed code?** On Windows, choose **Manual setup → New code** to revoke previous pairings. Scan the new code only on trusted phones. **Pair another PC → Forget PC** removes the saved connection from that phone. Turning receiving off stops transfers.
- **Installation blocked?** Check that the APK came from the official CopyBuffalo GitHub release. Managed devices may restrict app installation. Follow your administrator's policy.

The phone checks the PC certificate fingerprint before sending a credential over HTTPS. The pairing code contains a 32-character random credential and a 64-character SHA-256 certificate fingerprint. A new connection replaces the saved connection only after the PC accepts it.

## Development

Build from this directory with `gradlew.bat assembleDebug` using JDK 21 and Android SDK 35. Debug builds have a separate application ID. Gradle takes the release version from the parent Windows project. The [release workflow](../docs/development.md#release-and-update-contract) signs the unsigned release APK and verifies the Android client against the Windows listener. Building never installs to a connected device.
