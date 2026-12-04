# VRCFaceTracking

My fork of [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking). For avatar setup, parameters, and modules, see [docs.vrcft.io](https://docs.vrcft.io).

Prebuilt releases are available for Windows and Linux. macOS is experimental and has to be built from source. You can run multiple tracking modules at once, limit each module to specific outputs (eyes, brows, mouth, tongue, or head), and view live module camera feeds under the developer section in Settings.

## Install

Download a build for your OS from [Releases](https://github.com/RealWhyKnot/VRCFaceTracking/releases).

### Windows

Run `VRCFaceTracking-Setup-<version>.exe`. It installs per user (no admin prompt), registers with SteamVR, and adds Start menu and Apps & features entries.

For a portable copy, unzip the `win-x64` archive and run `VRCFaceTracking.exe`. Existing settings and modules in `%AppData%\VRCFaceTracking` carry over from upstream.

### Linux

Unzip the archive and run `./VRCFaceTracking`. Minimal distros also need `libice6` and `libsm6`. Note that most tracking modules only ship Windows binaries, so check your module before switching.

### macOS

Prebuilt macOS releases aren't published because GitHub's hosted macOS runners don't have enough capacity. Build from source with the .NET 10 SDK (use `osx-x64` on Intel Macs):

```bash
dotnet publish src/VRCFaceTracking/VRCFaceTracking.csproj -c Release -r osx-arm64 --self-contained true -o build/macos
dotnet publish src/VRCFaceTracking.ModuleProcess/VRCFaceTracking.ModuleProcess.csproj -c Release -r osx-arm64 --self-contained true -o build/macos
./build/macos/VRCFaceTracking
```

SteamVR features aren't supported on macOS.

## Building

Requires the .NET 10 SDK (10.0.203+, pinned in `global.json`). Release downloads bundle the runtime.

On Windows:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Pass `-Installer` to publish `win-x64` and build the NSIS 3 installer in `build\installer`.

On Linux or macOS, run `dotnet build VRCFaceTracking.slnx -c Release`, or publish a standalone folder with `dotnet publish` as shown under [macOS](#macos) (swap `osx-arm64` for `linux-x64` or `linux-arm64` on Linux).

## License

Apache-2.0, same as upstream. See [LICENSE](LICENSE).
