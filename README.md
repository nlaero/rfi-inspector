# RFI Inspector

Windows desktop app that monitors ham radio audio (direct or via Ham Radio Deluxe / Virtual Audio Cable), detects and classifies RF interference, and logs events with radio frequency and mode.

**Windows only.** This is a .NET 8 WPF application using WASAPI shared-mode capture (NAudio). It will not run on Linux or macOS.

## Milestone 7 (current)

Windows distribution and auto-update:

- **Installer** — Velopack `Setup.exe` (per-user install under `%LocalAppData%`, Start Menu shortcut, Add/Remove Programs uninstall) wrapping a self-contained `dotnet publish` win-x64 build
- **GitHub Releases** — tag `vX.Y.Z` → CI publishes, packs, and uploads installer + update packages
- **In-app updates** — checks GitHub Releases on launch and via **Check for updates**; Velopack downloads and applies when running from an installed build
- App version is embedded from `Directory.Build.props` / release tags for comparison

Earlier milestones: WASAPI capture, spectrum/waterfall, detection, classification, Hamlib / Ham Radio Deluxe / Manual CAT, SQLite logging, settings persistence, optional interference clips.

## Download & install

1. Open the latest [GitHub Release](https://github.com/nlaero/rfi-inspector/releases/latest).
2. Download **`RfiInspector-win-Setup.exe`** (name may include the version).
3. Run the Setup EXE (no admin elevation for the default per-user install).
4. Launch **RFI Inspector** from the Start Menu.

Uninstall from Windows **Settings → Apps** (or Add/Remove Programs), or run the uninstaller Velopack registers.

### Updating

- **Automatic check:** on startup the app queries GitHub Releases. If a newer version exists, you are prompted to download and restart.
- **Manual:** use **Check for updates** on the **Settings** tab.
- Installed builds apply updates with Velopack (download package → replace → restart).
- If you are running an unpackaged/dev build, the check still reports whether a newer release exists and can open the Releases page; self-update requires the Velopack install.

### Releasing (maintainers)

```text
git tag v0.7.1
git push origin v0.7.1
```

The **Release** workflow on `windows-latest` builds, tests, publishes self-contained win-x64, packs with `vpk`, and uploads assets to that tag’s GitHub Release.

## Requirements

- Windows 10/11 (x64)
- A WASAPI capture endpoint (sound card input, Ham Radio Deluxe’s capture device, or a Virtual Audio Cable)
- Optional: [Hamlib](https://hamlib.github.io/) `rigctld` for CAT, and/or Ham Radio Deluxe Rig Control (TCP IP Server on port 7809)
- **End users:** .NET runtime is bundled in the installer (self-contained publish)
- **Developers:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Build

```powershell
dotnet restore RfiInspector.sln
dotnet build RfiInspector.sln -c Release
dotnet test RfiInspector.sln -c Release
```

Publish + pack a local installer (Windows):

```powershell
./scripts/pack.ps1
# or with an explicit version:
./scripts/pack.ps1 -Version 0.7.1
```

Output lands in `artifacts/publish` (app) and `artifacts/releases` (Setup.exe + Velopack packages).

Framework-oriented publish only:

```powershell
dotnet publish src/RfiInspector/RfiInspector.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish
```

CI builds/tests/publishes/packs on `windows-latest` (see `.github/workflows/build.yml`). Tagged releases use `.github/workflows/release.yml`.

## Frequency sources

### Hamlib (`rigctld`)

1. Start `rigctld` for your radio, e.g. `rigctld -m <model> -r COMx -t 4532`.
2. In RFI Inspector **Settings**, choose **Hamlib**, set host/port (defaults `127.0.0.1` / `4532`).
3. Status should show **Connected** with dial frequency and mode. Logged events stamp the last-known Hz + mode.

### Ham Radio Deluxe (recommended for Nathan’s station)

RFI Inspector talks to **Ham Radio Deluxe Rig Control** over its stock TCP IP Server (default `127.0.0.1:7809`) — the same path companion modules and apps like WSJT-X use. No virtual COM ports and no Ham Radio Deluxe settings changes are required when Rig Control is already connected to the radio.

1. Leave Ham Radio Deluxe Rig Control running and connected to the radio (as in normal station use).
2. In RFI Inspector **Settings**, choose **Ham Radio Deluxe**. Host/port default to `127.0.0.1` / `7809`.
3. Status should show **Connected** with dial frequency and mode. The status tooltip shows the TCP endpoint or a clear error (connection refused, timeout, no radio).

Audio is **not** delivered over Ham Radio Deluxe TCP (control/CAT only). Pick the same WASAPI capture device other station apps use (radio USB codec or Virtual Audio Cable) — frequency and audio paths are independent. When Ham Radio Deluxe is selected, RFI Inspector prefers radio-like / VAC devices over the Windows default mic (often Realtek Microphone Array).

### Manual

In **Settings**, choose **Manual**, enter dial MHz and mode. Always “connected”; useful when CAT or Ham Radio Deluxe is unavailable.

## Using with Ham Radio Deluxe / Virtual Audio Cable (audio)

RFI Inspector does **not** use a special Ham Radio Deluxe audio API. It listens to a normal Windows capture device in **WASAPI shared mode**, so another app (Ham Radio Deluxe, WSJT-X, etc.) can use the same endpoint at the same time.

### Option A — Same capture device as Ham Radio Deluxe

1. In Ham Radio Deluxe, note which Windows recording device is selected for radio audio.
2. In RFI Inspector, open the **Settings** tab, pick that same device under **Capture device**, then return to **Monitor**.
3. Click **Start monitoring**. The level meter, spectrum, and waterfall should respond to radio audio.

### Option B — Virtual Audio Cable

If you prefer to isolate or fan-out audio:

1. Install a virtual cable (e.g. [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) or similar).
2. Route radio / Ham Radio Deluxe output into the cable’s **playback/input** side (per that product’s docs).
3. In RFI Inspector **Settings** (and optionally Ham Radio Deluxe), select the cable’s **capture/recording** endpoint.
4. On **Monitor**, start monitoring and confirm the meter and spectrum move.

Shared mode keeps latency modest while allowing multiple listeners. Capture requests ~20 ms WASAPI latency; the OS may round to the device period. Mono samples are enqueued into a ring buffer from the capture callback (non-blocking); STFT runs on the UI timer so the WASAPI thread is never blocked by FFT work.

## Event log & clips

- Database default path: `%LocalAppData%\RfiInspector\events.db`
- Settings: `%LocalAppData%\RfiInspector\settings.json`
- Rows are written when active detections/interferers are present, debounced (~5 s, sooner on meaningful change) so the UI timer does not spam SQLite
- **Settings → Save isolated interferer clips** enables short WAV snippets for configured classes (defaults: SteadyCarrier, PowerLineBuzz, BroadbandNoise, ImpulseSpike, Unknown). Clips are throttled (~15 s) and linked via `events.clip_path`
- **Settings** also holds capture device, frequency source (Hamlib / Ham Radio Deluxe / Manual), and update check; **Monitor** keeps Start/Stop, level meter, SNR threshold, charts, interferers, and event log
- **Interference over time** chart draws one colored line per interferer track (offset Hz vs time) with a color key; click a line or legend entry to select detail
- **Event log** panel lists recent rows (shows a clip marker when present); **Export CSV** writes events+detections including `clip_path`

## Solution layout

```
RfiInspector.sln
Directory.Build.props          # shared Version (release tags override)
scripts/pack.ps1               # local publish + Velopack pack
src/RfiInspector/              # WPF app + Velopack update UI
src/RfiInspector.Audio/        # WASAPI capture + device enumeration (NAudio)
src/RfiInspector.Analysis/     # STFT, detection, rule-based classification (ISignalClassifier)
src/RfiInspector.Cat/          # Hamlib TCP, Ham Radio Deluxe TCP, manual frequency sources
src/RfiInspector.Logging/      # SQLite, settings JSON, clips, CSV, ReleaseVersion
tests/RfiInspector.Analysis.Tests/
tests/RfiInspector.Cat.Tests/
tests/RfiInspector.Logging.Tests/
```

## License

See repository license when added. For Nathan Laero / personal ham radio use unless otherwise stated.
