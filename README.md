# RFI Inspector

Windows desktop app that monitors ham radio audio (direct or via HRD / Virtual Audio Cable), detects and classifies RF interference, and logs events with radio frequency and mode.

**Windows only.** This is a .NET 8 WPF application using WASAPI shared-mode capture (NAudio). It will not run on Linux or macOS.

## Milestone 6 (current)

Polish on top of CAT + SQLite logging:

- **Settings persistence** — JSON at `%LocalAppData%\RfiInspector\settings.json` restores selected capture device, frequency source (Hamlib/HRD/Manual) + related fields, SNR threshold, window size/position, and manual MHz/mode
- **Optional audio clips** — when enabled, a few seconds of recent audio are written as WAV under `%LocalAppData%\RfiInspector\clips\` (or a configured folder) for interference-class detections (carrier / buzz / broadband / impulse / unknown by default). Clip path is stored on the event and shown in the log / CSV
- Spectrum, waterfall, detection, classification, Hamlib/HRD/Manual CAT, and SQLite event logging from earlier milestones remain

Next up: Windows installer + GitHub Releases auto-update (Milestone 7).

## Requirements

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A WASAPI capture endpoint (sound card input, HRD’s capture device, or a Virtual Audio Cable)
- Optional: [Hamlib](https://hamlib.github.io/) `rigctld` for CAT, and/or Ham Radio Deluxe with 3rd-party serial enabled

## Build

```powershell
dotnet restore RfiInspector.sln
dotnet build RfiInspector.sln -c Release
dotnet test RfiInspector.sln -c Release
```

Publish a framework-dependent `win-x64` folder (optional; WPF/Audio declare that RID):

```powershell
dotnet publish src/RfiInspector/RfiInspector.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish
```

Then run `artifacts\publish\RfiInspector.exe`.

CI builds the same targets on `windows-latest` via GitHub Actions (see `.github/workflows/build.yml`).

## Frequency sources

### Hamlib (`rigctld`)

1. Start `rigctld` for your radio, e.g. `rigctld -m <model> -r COMx -t 4532`.
2. In RFI Inspector, choose **Hamlib**, set host/port (defaults `127.0.0.1` / `4532`).
3. Status should show **Connected** with dial frequency and mode. Logged events stamp the last-known Hz + mode.

### HRD 3rd-party serial (recommended for Nathan’s station)

RFI Inspector does **not** use HRD DDE in v1. Use HRD’s 3rd-party / virtual serial CAT echo instead:

1. In Ham Radio Deluxe, open **Tools → Program Options** (wording varies by version) and enable **3rd Party Software** / serial CAT output.
2. Pick a COM port and baud (often 9600). If you use a null-modem / virtual pair (e.g. com0com), note the port HRD writes to and the peer port other apps read.
3. In RFI Inspector, choose **HRD**, enter that readable COM port and baud.
4. Confirm status shows frequency. The client polls with `FA;` / `IF;` and parses Kenwood-style replies.

Audio still comes from a shared WASAPI device or Virtual Audio Cable (below) — frequency and audio paths are independent.

### Manual

Choose **Manual**, enter dial MHz and mode. Always “connected”; useful when CAT/HRD is unavailable.

## Using with HRD / Virtual Audio Cable (audio)

RFI Inspector does **not** use a special HRD audio API. It listens to a normal Windows capture device in **WASAPI shared mode**, so another app (HRD, WSJT-X, etc.) can use the same endpoint at the same time.

### Option A — Same capture device as HRD

1. In HRD, note which Windows recording device is selected for radio audio.
2. In RFI Inspector, open the **Capture device** combo and pick that same device.
3. Click **Start monitoring**. The level meter, spectrum, and waterfall should respond to radio audio.

### Option B — Virtual Audio Cable

If you prefer to isolate or fan-out audio:

1. Install a virtual cable (e.g. [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) or similar).
2. Route radio/HRD output into the cable’s **playback/input** side (per that product’s docs).
3. In RFI Inspector (and optionally HRD), select the cable’s **capture/recording** endpoint.
4. Start monitoring and confirm the meter and spectrum move.

Shared mode keeps latency modest while allowing multiple listeners. Capture requests ~20 ms WASAPI latency; the OS may round to the device period. Mono samples are enqueued into a ring buffer from the capture callback (non-blocking); STFT runs on the UI timer so the WASAPI thread is never blocked by FFT work.

## Event log & clips

- Database default path: `%LocalAppData%\RfiInspector\events.db`
- Settings: `%LocalAppData%\RfiInspector\settings.json`
- Rows are written when active detections/interferers are present, debounced (~5 s, sooner on meaningful change) so the UI timer does not spam SQLite
- **Save interference audio clips** checkbox enables short WAV snippets for configured classes (defaults: SteadyCarrier, PowerLineBuzz, BroadbandNoise, ImpulseSpike, Unknown). Clips are throttled (~15 s) and linked via `events.clip_path`
- **Event log** panel lists recent rows (shows a clip marker when present); **Export CSV** writes events+detections including `clip_path`

## Solution layout

```
RfiInspector.sln
src/RfiInspector/              # WPF app (spectrum, waterfall, detections, CAT UI, log viewer)
src/RfiInspector.Audio/        # WASAPI capture + device enumeration (NAudio)
src/RfiInspector.Analysis/     # STFT, detection, rule-based classification (ISignalClassifier)
src/RfiInspector.Cat/          # Hamlib TCP, HRD serial, manual frequency sources
src/RfiInspector.Logging/      # SQLite event store, settings JSON, clip buffer/WAV, CSV export
tests/RfiInspector.Analysis.Tests/
tests/RfiInspector.Cat.Tests/
tests/RfiInspector.Logging.Tests/
```

## License

See repository license when added. For Nathan Laero / personal ham radio use unless otherwise stated.
