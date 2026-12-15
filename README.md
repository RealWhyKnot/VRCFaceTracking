<p align="center">
  <img src=".github/assets/banner.png" alt="VRCFaceTracking" width="100%">
</p>

<p align="center">
  <a href="https://github.com/RealWhyKnot/VRCFaceTracking/releases/latest"><img src=".github/assets/download.svg" alt="Download the latest stable release"></a>
  <a href="#install"><img src=".github/assets/install.svg" alt="Install VRCFaceTracking"></a>
  <a href="https://docs.vrcft.io/"><img src=".github/assets/docs.svg" alt="VRCFaceTracking documentation"></a>
</p>

<p align="center">
  <a href="https://github.com/RealWhyKnot/VRCFaceTracking/releases/latest"><img src="https://img.shields.io/github/v/release/RealWhyKnot/VRCFaceTracking?label=&amp;color=436d27" height="24" alt="Latest stable version"></a>
  <a href="https://github.com/RealWhyKnot/VRCFaceTracking/releases"><img src="https://img.shields.io/github/v/release/RealWhyKnot/VRCFaceTracking?include_prereleases&amp;filter=*-beta&amp;label=&amp;color=99445d" height="24" alt="Latest beta version"></a>
</p>

VRCFaceTracking reads eye and face tracking from your headset and drives your VRChat avatar with it over OSC.

This is my fork of [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking). For avatar setup, parameters, and tracking modules, see [docs.vrcft.io](https://docs.vrcft.io/).

## What this fork adds

Tracking modules run in separate processes and restart on their own if one crashes. You can run several modules at once and limit each one to specific outputs (eyes, brows, mouth, tongue, or head).

When a module sends camera images, a **Camera streams** card shows up on **Home**. Feeds start blurred, with toggles for center guides and freezing a frame, plus Recenter and Recalibrate controls when the module provides them.

Avatars that use VRChat's own face tracking are detected automatically and receive native face data. Standard OSC avatars get normal avatar parameters.

If you use an external tracker like Baballonia or Steam Frame, turn on **External tracker input** in **Settings** (loopback only, port 8888 by default) to fill in any eye or face signals that no loaded module drives.

On Windows and Linux, the app registers with SteamVR and can start and close with it. Release builds check GitHub for updates on startup. Both options live in Settings.

<details>
<summary><strong>Tracking adjustments</strong></summary>

**Tracking Settings** puts a master **Adjust tracking** switch and a live preview of raw and adjusted values above the adjustment cards. These are the controls on `main`. Released versions may differ.

- **Calibration** keeps your learned range over hours of use, applies the same change to both sides of your face to keep expressions even, and has just a **Strength** slider and a **Start over** button.
- **Smoothing** uses one **Amount** slider for jitter, plus a toggle if you want mouth and jaw movement unfiltered.
- **Eyes** has eyelid matching (with wink preservation), close assist, eye turning limits, and horizontal alignment.
- **Mouth** handles idle mouth closing, closed-lip clipping, and closing the jaw slightly when your lips press shut.
- **Fill-ins** estimate missing avatar expressions from signals your headset already tracks, and pause automatically on avatars using VRChat's own face tracking.
- **Auto-fixes** quiet your mouth while silent using VRChat's voice level, mirror a stuck eyelid, relax your face when tracking freezes, limit lip roll-in, and keep both eyes level vertically.
- **Expression ranges** set minimum and maximum limits for individual face shapes.

</details>

## Install

Download a build from [Releases](https://github.com/RealWhyKnot/VRCFaceTracking/releases). Prebuilt releases are available for Windows and Linux and bundle the .NET runtime.

### Windows

Run `VRCFaceTracking-Setup-<version>.exe` (x64). It installs for your Windows account without an admin prompt, registers with SteamVR, and adds Start menu and Installed apps entries.

For a portable copy, or on Windows ARM64, extract the `win-x64` or `win-arm64` zip anywhere outside `Program Files` and run `VRCFaceTracking.exe`.

Settings and installed modules live in `%AppData%\VRCFaceTracking`, the same folder upstream and the Steam version use, so an existing setup carries over. Install your headset's tracking module from **Module Registry**, then launch VRChat with OSC enabled.

### Linux

> [!NOTE]
> Most tracking modules only ship Windows binaries, so check your module before switching. Minimal distros also need `libice6` and `libsm6`.

Run these commands from a folder containing one `linux-x64` or `linux-arm64` archive.

```bash
mkdir vrcft &&
  tar -xzf VRCFaceTracking-*-linux-*.tar.gz -C vrcft &&
  cd vrcft &&
  chmod +x VRCFaceTracking &&
  ./VRCFaceTracking
```

### macOS

macOS is experimental. SteamVR features aren't supported. Prebuilt macOS releases aren't published because GitHub's hosted macOS runners don't have enough capacity. Build from source with the .NET 10 SDK (use `osx-x64` on Intel Macs).

```bash
dotnet publish src/VRCFaceTracking/VRCFaceTracking.csproj \
  -c Release -r osx-arm64 --self-contained true -o build/macos
dotnet publish src/VRCFaceTracking.ModuleProcess/VRCFaceTracking.ModuleProcess.csproj \
  -c Release -r osx-arm64 --self-contained true -o build/macos
./build/macos/VRCFaceTracking
```

## Building

Requires the .NET 10 SDK (`10.0.203` or newer, pinned in `global.json`).

On Windows, run this from the repository root.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Pass `-Configuration Release` for a release build, `-Publish` to publish `win-x64` to `build\publish`, or `-Installer` to publish `win-x64` and build the NSIS 3 installer in `build\installer`.

On Linux or macOS, run `dotnet build VRCFaceTracking.slnx -c Release`, or publish a standalone folder with the two `dotnet publish` commands under [macOS](#macos) (swap `osx-arm64` for `linux-x64` or `linux-arm64` on Linux).

## Privacy and contributing

VRCFaceTracking collects no personal data, analytics, or telemetry, and logs stay on your machine. See [PRIVACY.md](PRIVACY.md) for the network connections the app makes.

I maintain this fork on my own. Open an issue before sending a pull request. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Apache-2.0, same as upstream. See [LICENSE](LICENSE).
