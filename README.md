# SpaceCat

**SpaceCat** is an open-source Windows 10/11 launcher for running Android-x86 in a QEMU virtual machine.

This repository is the first runnable MVP: a native Windows WPF launcher that configures QEMU, creates a QCOW2 virtual disk, and starts/stops an Android-x86 guest.

> SpaceCat is a launcher and VM manager, not a new Android operating system. Android-x86 and QEMU are separate projects and must be installed/downloaded separately.

## MVP features

- Windows 10/11 x64 WPF desktop application (.NET 8).
- Configure Android-x86 ISO, QEMU system binary, and qemu-img.
- Create a QCOW2 virtual disk.
- Configure guest RAM and CPU cores.
- Start and stop the virtual machine.
- Persist settings in `%AppData%\SpaceCat`.
- Activity log and basic validation.

## Requirements

- Windows 10/11 x64.
- .NET 8 SDK (to build from source).
- QEMU for Windows, including `qemu-system-x86_64.exe` and `qemu-img.exe`.
- A compatible Android-x86 ISO, obtained from its official project or a trusted distribution.
- Hardware virtualization enabled in firmware. WHPX acceleration requires the Windows Hypervisor Platform optional feature.

## Build and run

Open PowerShell in the repository root:

```powershell
dotnet build .\src\SpaceCat.Launcher\SpaceCat.Launcher.csproj -c Release
dotnet run --project .\src\SpaceCat.Launcher\SpaceCat.Launcher.csproj
```

## First boot

1. Install QEMU for Windows from a trusted source.
2. Launch SpaceCat.
3. Browse to `qemu-system-x86_64.exe` and `qemu-img.exe`.
4. Select your Android-x86 ISO.
5. Create a virtual disk (the default is 32 GB).
6. Choose conservative RAM/CPU values and press **Start Android**.
7. In the Android installer, install Android to the virtual disk. On subsequent boots, remove/eject the ISO in settings or change the boot configuration (the ISO is currently attached on every launch in this MVP).

## Important limitations

- The first MVP uses QEMU's standard display device; 3D acceleration and gaming performance are not guaranteed.
- Key mapping, multi-instance support, snapshots, automatic Android installation, and an installer are roadmap items.
- WHPX support depends on the installed QEMU build and Windows features.
- SpaceCat does not bypass anti-cheat, app security, or platform restrictions.

## License and third-party software

SpaceCat source code is provided under the MIT License. Android-x86, QEMU, and other third-party components remain governed by their own licenses. SpaceCat does not bundle proprietary Android images or Google services.

See [ROADMAP.md](ROADMAP.md).

## Automatic updates

The Windows launcher checks the latest stable GitHub Release when it starts. If a newer version is published, it asks before downloading and installing it. You can also use **Проверить обновления** in the launcher.

- Releases must include the `SpaceCat-win-x64.zip` asset; the release workflow creates it for tags named `v*`.
- To publish a release, push a version tag such as `v1.0.1`, or run **Publish SpaceCat release** manually from GitHub Actions and enter the version.
- The updater closes SpaceCat, replaces the launcher files, and restarts it. Your Android virtual disk and settings are stored outside the app folder and are not overwritten.
- Install SpaceCat in a folder writable by your Windows user (for example `%LocalAppData%\\Programs\\SpaceCat`). The updater does not request administrator privileges.
- Android-x86 and QEMU are not updated by this mechanism; only the SpaceCat launcher is.
