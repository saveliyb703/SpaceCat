# SpaceCat roadmap

## Milestone 0 — Cross-platform launcher MVP
- [x] Avalonia desktop launcher for Windows and macOS
- [x] Local settings
- [x] Android ISO selection
- [x] QEMU executable selection
- [x] QCOW2 virtual disk creation
- [x] Start/stop VM
- [x] Activity log and basic validation

## Milestone 1 — Reliable Android boot
- [ ] Validate Android-x86 images and document tested versions
- [ ] First-boot wizard and VM diagnostics
- [ ] Separate install boot from normal boot
- [ ] Safe defaults based on host RAM/CPU
- [ ] Test WHPX and software acceleration on Windows 10/11

## Milestone 2 — Emulator experience
- [ ] Resolution presets and fullscreen controls
- [ ] Keyboard/mouse mapping editor
- [ ] Audio and clipboard integration where supported
- [ ] VM snapshots and backup/restore
- [ ] Better VM lifecycle and graceful shutdown

## Milestone 3 — Performance and usability
- [ ] Graphics acceleration research and compatibility matrix
- [ ] Multiple Android instances
- [x] Update checker
- [ ] Installer and signed release builds
- [ ] Host hardware compatibility diagnostics

## Non-goals
- No bundled proprietary Android image or Google services.
- No anti-cheat bypasses, game cheats, or account automation.
- No claim of native-GPU performance until validated on real hardware.
