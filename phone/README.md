# CopyBuffalo Phone

Android 8 or later. Share a text selection or a single image to **CopyBuffalo Phone**, or add **Send clipboard to PC** to Quick Settings. The PC and phone need to be on the same private network.

Install **CopyBuffaloPhone.apk** from the [Windows release](https://github.com/Arkanoidvfx/CopyBuffalo/releases/latest). If the old debug app is installed, uninstall that app first. Pair again after migrating. On the PC open **Settings → Phone** and allow receiving. On the phone scan the QR code directly from your PC and tap **Test**. Treat the code as a secret.

The client checks the paired PC certificate fingerprint before sending a bearer credential over HTTPS. The default port is 48612. The pairing code contains a 32-character random credential and a 64-character SHA-256 certificate fingerprint. An IP address change may require scanning again.

## Development

Build from this directory with `gradlew.bat assembleDebug` using JDK 21 and Android SDK 35. Debug builds have a separate application ID. Gradle takes the release version from the parent Windows project. The [release workflow](../docs/development.md#release-and-update-contract) signs the unsigned release APK and verifies the Android client against the Windows listener. Building never installs to a connected device.
