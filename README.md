# VRCFaceTracking

My fork of [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking). For avatar setup, parameters, and modules, see [docs.vrcft.io](https://docs.vrcft.io).

Runs on Windows and Linux, with experimental macOS builds included in releases (CI builds and tests Windows and Linux). You can run multiple tracking modules at once, limit each module to specific outputs (eyes, brows, mouth, tongue, or head), and view live module camera feeds under the developer section in Settings.

## Install

Download a build for your OS from [Releases](https://github.com/RealWhyKnot/VRCFaceTracking/releases).

### Windows

Run `VRCFaceTracking-Setup-<version>.exe`. It installs per user (no admin prompt), registers with SteamVR, and adds Start menu and Apps & features entries.

For a portable copy, unzip the `win-x64` archive and run `VRCFaceTracking.exe`. Existing settings and modules in `%AppData%\VRCFaceTracking` carry over from upstream.

### Linux

Unzip the archive and run `./VRCFaceTracking`. Minimal distros also need `libice6` and `libsm6`. Note that most tracking modules only ship Windows binaries, so check your module before switching.

### macOS

Unzip the archive and run `./VRCFaceTracking`. If Gatekeeper blocks it, run `xattr -dr com.apple.quarantine <extracted folder>`. SteamVR features aren't supported on macOS.

## Building

Requires the .NET 10 SDK (10.0.203+, pinned in `global.json`). Release downloads bundle the runtime.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Pass `-Installer` to publish `win-x64` and build the NSIS 3 installer in `build\installer`.

## License

Apache-2.0, same as upstream. See [LICENSE](LICENSE).
