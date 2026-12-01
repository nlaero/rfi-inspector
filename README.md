# RFI Inspector

Windows desktop app that monitors ham radio audio (direct or via HRD / Virtual Audio Cable), detects and classifies RF interference, and logs events with radio frequency and mode.

**Windows only.** This is a .NET 8 WPF application using WASAPI shared-mode capture (NAudio). It will not run on Linux or macOS.

## Milestone 4 (current)

Rule-based signal classification on tracked peaks/detections via `ISignalClassifier` (shipped implementation: `RuleBasedSignalClassifier`). Categories cover FT8/FT4, CW, SSB voice, steady carrier, power-line buzz, broadband noise, impulse/spike, and other/unknown. The detections list shows the class next to offset / SNR / duration. Spectrum, waterfall, noise floor, peak tracking, and interferer count from Milestone 3 remain.

Default passband view is **0–3000 Hz** (typical SSB IF). Later milestones add CAT, SQLite logging, and installer/updates.

## Requirements

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A WASAPI capture endpoint (sound card input, HRD’s capture device, or a Virtual Audio Cable)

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

## Using with HRD / Virtual Audio Cable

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

## Solution layout

```
RfiInspector.sln
src/RfiInspector/              # WPF app (spectrum, waterfall, detections UI)
src/RfiInspector.Audio/        # WASAPI capture + device enumeration (NAudio)
src/RfiInspector.Analysis/     # STFT, detection, rule-based classification (ISignalClassifier)
src/RfiInspector.Cat/          # Stub (Hamlib / manual frequency later)
src/RfiInspector.Logging/      # Stub (SQLite / CSV later)
tests/RfiInspector.Analysis.Tests/
```

## License

See repository license when added. For Nathan Laero / personal ham radio use unless otherwise stated.
