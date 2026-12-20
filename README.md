# SpaceCat

**SpaceCat** is an open-source desktop launcher for running Android-x86 in a QEMU virtual machine. The launcher is cross-platform and is packaged for Windows 10/11 and macOS (Intel and Apple Silicon).

SpaceCat is a launcher and VM manager, not a new Android operating system. Android-x86 and QEMU are separate projects and must be installed/downloaded separately.

## Features

- Native desktop UI for Windows and macOS, built with Avalonia UI.
- Configure an Android-x86 ISO, QEMU system binary, and `qemu-img`.
- Create a QCOW2 virtual disk; configure guest RAM and CPU cores.
- Start and stop the virtual machine, with an activity log.
- Remember settings between launches.
- Check for launcher updates (Windows can update in-app; macOS opens the matching release download).

## Requirements

### macOS

- macOS 11 or later.
- QEMU: install with [Homebrew](https://brew.sh/) using `brew install qemu`.
- A compatible Android-x86 ISO from its official project or a trusted distribution.
- On Intel Macs, QEMU can use HVF hardware acceleration. On Apple Silicon, Android-x86 is an x86 guest and must use QEMU's software translation (TCG), which is substantially slower; this is not an ARM-native Android emulator.
- Release builds are ad-hoc signed, but are not Developer ID signed or notarized. Gatekeeper may still block the first launch. Control-click `SpaceCat.app`, choose **Open**, and confirm. If macOS reports that the app is damaged, and you trust the download from the official release, remove its quarantine attribute with `xattr -dr com.apple.quarantine /Applications/SpaceCat.app`, then open it again.

### Windows

- Windows 10/11 x64.
- QEMU for Windows, including `qemu-system-x86_64.exe` and `qemu-img.exe`.
- WHPX acceleration requires the Windows Hypervisor Platform optional feature. Software emulation is also available.

### Build from source

- .NET 8 SDK.

```bash
dotnet build ./src/SpaceCat.Launcher/SpaceCat.Launcher.csproj --configuration Release
dotnet run --project ./src/SpaceCat.Launcher/SpaceCat.Launcher.csproj
```

On macOS, install QEMU before launching SpaceCat. The launcher searches the current `PATH` and the standard Homebrew locations (`/opt/homebrew/bin` and `/usr/local/bin`) automatically; you can also browse to the QEMU executables.

## First boot

1. Install QEMU and obtain an Android-x86 ISO from a trusted source.
2. Launch SpaceCat and select the ISO. The launcher auto-detects Homebrew QEMU where possible; otherwise browse to `qemu-system-x86_64` and `qemu-img` (Windows: their `.exe` files).
3. Create a virtual disk (the default is 32 GB), then choose conservative RAM/CPU values and press **Start Android**.
4. In the Android installer, install Android onto the virtual disk. The ISO remains attached on every launch in this MVP, so continue to the installed system using the guest's boot menu or eject/change the ISO using the QEMU options as needed.

The disk and settings are kept separately from the application. On macOS, settings and the default virtual disk are stored under `~/Library/Application Support/SpaceCat`.

## Releases

- Windows release: `SpaceCat-win-x64.zip`.
- Intel Mac: `SpaceCat-macos-x64.zip` containing `SpaceCat.app`.
- Apple Silicon Mac: `SpaceCat-macos-arm64.zip` containing `SpaceCat.app`.
- Push a version tag such as `v1.0.1`, or run **Publish SpaceCat release** in GitHub Actions and provide the version.
- macOS apps are ad-hoc signed but not Developer ID signed or notarized; first-launch Gatekeeper approval may be required. The updater links to the correct architecture's release package, but installation on macOS is manual (replace the app in Applications).

## Limitations

- QEMU's standard display is used; 3D acceleration and gaming performance are not guaranteed.
- Apple Silicon runs the x86 Android guest through software translation; performance may be limited.
- Key mapping, multi-instance support, snapshots, automatic Android installation, and an installer are roadmap items.
- SpaceCat does not bypass anti-cheat, app security, or platform restrictions.

## License and third-party software

SpaceCat source code is provided under the MIT License. Android-x86, QEMU, and other third-party components remain governed by their own licenses. SpaceCat does not bundle proprietary Android images or Google services.

See [ROADMAP.md](ROADMAP.md).
