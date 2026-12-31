# Decisions — Lienzo

Format of each entry: what was decided, why, which alternatives were discarded, and the date. Entries are not deleted; if a decision changes, a new one is added that replaces the previous one, and the old one is marked "Replaced by D-XXX".

---

## D-001 — Native stack with .NET 10 and Avalonia

- **Date:** 2026-12-19 (before starting the code)
- **Decision:** .NET 10 (LTS) with C#, UI in Avalonia and MVVM with CommunityToolkit.Mvvm. Rendering with SkiaSharp.
- **Why:** it is cross-platform (Linux X11/Wayland and Windows) with a single codebase, it is native, it does not use the web, and Mini already works in C#. Avalonia uses Skia internally, so the custom canvases share the same rendering engine.
- **Discarded:**
  - Electron, Tauri, WebView and any web UI, because of the project's philosophy.
  - WinUI 3, which only runs on Windows.
  - Qt/C++, because of the learning curve and because the rest of Mini's ecosystem is C#.
  - GTK# or Gir.Core, which have weak support on Windows.
  - ReactiveUI: CommunityToolkit.Mvvm is simpler and enough.

## D-002 — Two routes for FFmpeg: bundled LGPL libraries for the preview, system executable for export

- **Date:** 2026-12-19 (opened in phase 0; **closed before phase 4**)
- **Decision:**
  - **Preview and decoding:** **LGPL** shared FFmpeg libraries, of a fixed version, **bundled with the app** and loaded from `<app folder>/ffmpeg`, never from the system. Bindings: FFmpeg.AutoGen of the same version.
    - Pinned version: **FFmpeg 8.1** (BtbN FFmpeg-Builds, release `autobuild-2026-11-30-12-45`; `ffmpeg-n8.1.3-1018-g945159fc5b-<platform>-lgpl-shared-8.1`) with **FFmpeg.AutoGen 8.1.0**.
    - Linux: `libavcodec.so.62`, `libavformat.so.62`, `libavutil.so.60`, `libswscale.so.9`, `libswresample.so.6`. Windows: the equivalent DLLs of the `win64` build.
    - They are obtained with `tools/fetch-ffmpeg.sh` (Linux) or `tools/fetch-ffmpeg.ps1` (Windows), which download the pinned file, **verify the SHA-256** and copy the libraries to `third_party/ffmpeg/<platform>` (ignored by git: no binaries are versioned). The `.csproj` of `Lienzo.Media` copies them to `ffmpeg/` next to the executable.
    - SHA-256 Linux `179ac9ed630bb93420b17fd21a4c790cf32e10e6a171ea40decff096d103f727` (verified by downloading); Windows `ee25bbe9f737686b2184ff119cada3f3db3371e73d9a5839c63feaee84537d4e` (taken from the GitHub digest; the Windows script **was not run**).
  - **Export:** the system `ffmpeg` executable, or the one chosen in Settings, run as a process with a `filter_complex` generated from the timeline and progress through `-progress pipe:1`. _(The `filter_complex` was replaced by D-041, and the app now ships its own executable: D-044.)_
- **Why:**
  - FFmpeg.AutoGen ties the code to a major version; with a bundled version, Mint, Fedora and Windows run **the same code and the same libraries**.
  - The preview needs frame-by-frame access with low latency; the CLI is the most robust option for codecs and hardware acceleration when exporting, and it keeps its failures separate from the app's.
- **Why the GPL license of the export `ffmpeg` does not affect Lienzo:**
  - It is run as an **independent process**, communicating through arguments and pipes. It is neither linked nor redistributed with the app: it is the user's own (or the one they choose).
  - The only thing linked by Lienzo are the **LGPL** libraries (without `--enable-gpl`, without libx264/libx265), dynamically and replaceable by the user.
  - LGPL obligations when redistributing: include `LICENSE.txt` and the notice that FFmpeg is used (the script copies it next to the `.so` files), and offer the source code of that build (BtbN publishes the exact commit: `n8.1.3-1018-g945159fc5b`).
  - Consequence: the LGPL build **does not include libx264/libx265**, but it is not used for encoding; exporting H.264 needs the system `ffmpeg`.
- **Discarded:**
  - Depending on the system FFmpeg (6.1 on Mint, 7+ on Fedora, nothing on Windows): it forces one backend per version.
  - FFmpeg 7.1: BtbN no longer publishes it (only 8.1 and 9.1).
  - LibVLCSharp (poor frame-by-frame control) and GStreamer (heavy on Windows).
  - Exporting with the libraries: much more code and more possible failures.
- **Cost:** the libraries weigh about **140 MB** (libavcodec 95 MB). Trimming them (an own build with only the needed codecs) is left for phase 7.
- **Verified:** loading and version in tests (`FFmpegLibrariesTests`), H.264/VP9/audio/image decoding, exact seeks with long GOP and VFR. **Unverified:** Windows and Fedora.

## D-020 — VAAPI in the preview: only if the system libva is new enough

- **Date:** 2026-12-19
- **Finding:** BtbN's libraries call libva through trampolines (implib-gen). If a symbol is missing, the **whole process aborts** (`Assertion in generated code`; it is not a catchable exception). This build needs `vaMapBuffer2` (libva ≥ 2.21) and **Mint 22 ships libva 2.20**, so VAAPI **cannot be used** with the bundled libraries on Mint 22.
- **Decision:**
  - `FFmpegLibraries.IsVaapiUsable` checks with `NativeLibrary` that `libva.so.2` exports `vaMapBuffer2`, that `/dev/dri` exists and that libva-drm is there; if not, decoding is in software (with no visible error).
  - The `PreviewHardwareDecoding` option is `false` by default.
  - The VAAPI path (device, `get_format`, `av_hwframe_transfer_data`) is implemented, but **it could not be checked on any machine**.
- **Discarded:** compiling an own FFmpeg against libva 2.20 (maintaining an own build); trying variants until one starts (the root cause is already identified).
- **Impact:** on the reference hardware the preview is in software; the phase 4 metrics reflect it. **Export** through VAAPI is not affected (it uses the system `ffmpeg`).

## D-021 — Exact time and immutable timeline

- **Date:** 2026-12-19
- **Decision:**
  - The whole model uses `MediaTime(long Ticks)` with **705,600,000 ticks per second**, divisible by 24/25/30/48/50/60, their 1000/1001 variants and by 44.1/48 kHz. Never `double` seconds. `FrameRate(Num, Den)` is rational; conversions use `Int128`.
  - Cutting and trimming snap to an exact frame.
  - `Clip`s are immutable `record`s; each edit replaces the `ImmutableArray<Clip>` of the affected tracks (`TimelineEdit`), and undo swaps before and after.
  - The viewer follows an abstract `IPlaybackClock` (today the system clock; in phase 5 audio will be the master clock without rewriting the viewer).
  - Decoding off the UI thread, with a frame cache bounded by bytes (160 MB), cancellation of the last pending seek and dropping of late frames (counted).
- **Why:** with `double`, repeated cuts accumulate error; integer ticks avoid it (test of 200 random cuts at 4 frame rates, with no drift).
- **Precise seek:** it goes back to the previous keyframe and decodes forward (it continues sequentially if the target is less than 3 s away). Tests with long GOP and VFR generated with ffmpeg.
- **Discarded:** `double` seconds, time in integer frames (useless for audio and VFR).

## D-022 — Audio decoded to 48 kHz stereo float32, by sample

- **Date:** 2026-12-20
- **Decision:**
  - `IAudioDecoder` (implemented by `FFmpegAudioDecoder` with `libswresample`) always delivers interleaved **float32, 48 kHz, 2-channel** PCM, whatever the source rate or channel count.
  - `ReadAt(position)` returns a block that starts exactly at the sample containing `position` (rounding down): it goes back to the previous packet, decodes forward and discards the earlier samples. Consecutive calls cover the stream with no gaps or overlaps. If the PTS jumps or starts negative (priming), it trims or inserts silence to align time 0.
  - The resampler is flushed at the end of the stream so the last samples are not lost.
- **Why:** 48 kHz is the project rate (`VideoSettings.SampleRate`) and divides exactly into ticks (14,700 ticks per sample); float avoids quantizing in the mix and in fades (conversion to 16 bits, if needed, happens at the output); the per-sample contract simplifies the phase 5b mixer.
- **Discarded:** delivering each file's native rate (it would force resampling each clip when mixing), 16 bits (loses dynamic range in the mix), blocks aligned only by PTS without per-sample trimming (one-sample gaps or overlaps).

## D-023 — Audio mixing: audio tracks, solo/mute, linear fades and unclipped float

- **Date:** 2026-12-20
- **Decision:**
  - `AudioTimeline` is an immutable copy of the audio tracks (built on the UI thread, like `PreviewTimeline`). `AudioMixer` mixes 48 kHz stereo float blocks requested by **sample index** (`Mix(startSample, frameCount)`), without reading the document.
  - Sound comes **only from clips on audio tracks**: a video's linked audio is a clip on an audio track and, after "Detach audio", it is still there exactly once. The video clip never adds audio on its own, so there is no doubled sound.
  - **Mute / solo:** an audio track sounds if it is not muted and, when any track is soloed, if it is soloed. Mute wins over solo. Track and clip volumes are multiplied (linear; a negative value counts as 0).
  - **Fades:** fade in from 0 to 1 over `FadeIn` and fade out from 1 to 0 over `FadeOut`, per sample; if they overlap they are multiplied, and if they last longer than the clip they are cut to its duration.
  - **No clipping in the mix:** it sums in float and keeps the headroom; conversion/limiting at the output is left to the OpenAL engine (5d).
  - Each clip occupies the samples closest to its timeline times, and the source sample maps 1:1 at 48 kHz.
  - Decoders are opened per clip, reused and closed by LRU (16 by default). A missing file or a decoding error contributes silence without stopping the mix.
- **Why:** the model already stores a video's audio as a linked clip on an audio track; mixing both would double the sound after detaching. The per-sample contract lets the audio clock (5d) request contiguous blocks without gaps.
- **Discarded:** also mixing the video clip (double audio), clipping to [-1, 1] per block (loses range in mixes with several tracks), reopening decoders on every block.

## D-024 — Waveforms: min/max peaks per bucket, binary cache and drawing sampled per pixel

- **Date:** 2026-12-20
- **Decision:**
  - `WaveformBuilder` decodes the file with `IMediaBackend.OpenAudio` and stores per bucket the minimum and maximum of both channels: 50 buckets per second, bounded between 32 and 4096 buckets. Each frame's bucket is computed over the declared duration of the media; if the audio ends earlier, the remaining buckets stay at 0.
  - The cache goes in `<cache>/waveforms/<key>.wave` (binary: magic `LZW1`, duration, count and float32 min/max pairs). The SHA-256 key includes absolute path, size, modification date and bucket count; a damaged file or one with the wrong size is rebuilt.
  - It is generated in the background the first time `TimelineCanvas` draws an audio clip (`VideoDocumentViewModel.WaveformOf`), reusing the video thumbnail pattern. When a media path changes (relink) its entry is discarded and the drawing invalidated; a build in progress for the old path is ignored when it finishes.
  - The drawing samples the bucket corresponding to each visible pixel of the clip (mapping `SourceIn` and the clip duration) and draws a vertical line from minimum to maximum, with the amplitude clipped to [-1, 1], below the clip name.
- **Why:** a single strip of peaks per file takes a few KB and is drawn without decoding on the UI thread; the path+size+date key avoids showing stale waveforms after a replacement or relink. A video's linked audio also shows because the clip on the audio track references the same media.
- **Discarded:** decoding on the UI thread on every repaint (blocks the interface), saving a PNG image (depends on zoom and uses more disk), a fixed bucket resolution independent of duration (bad for short or long clips) and not invalidating the cache on relink.

## D-025 — OpenAL output engine and audio master clock

- **Date:** 2026-12-20
- **Decision:**
  - **Mix and output format:** the engine consumes the `AudioMixer` PCM as D-022 defines it: **48 kHz, stereo, interleaved float32**, unclipped in the mix (D-023). Just before queueing each block every sample is clipped to [-1, 1] (hard limiter, no compressor) and sent to OpenAL as `AL_FORMAT_STEREO_FLOAT32` (`AL_EXT_float32` extension, present in OpenAL Soft 1.23.1). If an implementation does not expose it, it is converted to the same format as `AL_FORMAT_STEREO16` with the same clipping. The context is created asking for 48 kHz (`ALC_FREQUENCY`); the engine does no rate conversion of its own.
  - **Architecture:** `OpenAlAudioOutput` implements `IAudioOutput` and is the only thing that touches OpenAL: it opens the device chosen in Settings (`AudioOutputDevice`, or the default), creates a context and a source, and manages the buffers. `IAudioOutput` allows a fake output in tests. `AudioPlaybackClock` implements `IPlaybackClock`, is the master clock of `PreviewPlayer` (D-021) and has a dedicated thread ("Lienzo audio") that mixes, clips, queues and polls the output; the engine's buffers and arrays are fixed and reused (`AudioMixer` writes with `MixInto` into an engine buffer, without the engine allocating memory in steady state). The UI never decodes or mixes. OpenAL is loaded only on the first `Play` with audio, not at startup or when opening the document.
  - **System clock:** if the project has no audio clips (`AudioTimeline.HasAudio == false`), the device is not opened and the clock is `SystemPlaybackClock`. `SystemPlaybackClock` is also used if OpenAL is not available or the device fails (the reason is logged once and the preview goes on without sound), and for speeds without audio (see below). If audio clips are added while paused or playing, the engine switches to the audio clock from the current position; if all are removed, it goes back to the system clock and closes the device.
  - **Latency and buffers:** public, easy-to-tune constants in `AudioPlaybackClock`: **`BufferFrames = 1024`** frames (21.33 ms at 48 kHz), **`BufferCount = 4`** reusable buffers per source (85.33 ms of queued audio at most) and **`PollIntervalMilliseconds = 5`** ms of polling. Total latency goal (mix + queue + device period): **80–120 ms**; acceptable up to ~150 ms. On start the 4 buffers are filled before calling `Play`; during playback they are refilled as soon as there are processed buffers, keeping the queue full. The thread also wakes on any command.
  - **Silences and gaps:** `AudioMixer` returns zeros in the gaps between clips and outside clips; the engine queues those buffers like any other so the clock keeps advancing. A timeline gap is not an underrun. A project with no audio clips does not open the device (see above).
  - **Underrun:** if the transport is playing in audio mode, there is no pending seek/pause/speed change and the source stops because the queue ran out (or stops unexpectedly), the `Underruns` counter is incremented and logged with its number, and **the clock freezes at the last sample actually played** (the mix cursor at the end of the last queued buffer). The transport is not stopped, no old audio is repeated and no artificial silence is inserted: the audio thread discards what is left, mixes again from that same cursor, fills the 4 buffers and restarts the source. The video follows the clock, so it may hiccup briefly, but audio and video do not drift apart or accumulate drift. An intentional flush due to seek, pause, speed change or timeline change does not count as an underrun.
  - **Clock position:** each queued buffer carries the timeline sample of its first output sample. The audio thread unqueues processed buffers, reads `AL_SAMPLE_OFFSET` from the source (offset in frames inside the buffer that is playing) and computes `position_in_samples = current_buffer_start + frame_offset × speed`, with `position = position_in_samples × (TicksPerSecond / 48000)` using `Int128` (14,700 ticks per sample at 1×, 29,400 at 2×). The position is published in a protected snapshot on every poll (≤5 ms) and on every buffer change or command; `Position` returns that snapshot, without querying OpenAL from the UI thread. When paused it stays frozen at the last published position. On a pending seek or start it returns the target until the source starts. A seek during playback updates the target instantly, empties the queue and makes the audio thread stop the source, discard buffers, mix from the target, refill and start again. A timeline change replaces the immutable `AudioTimeline` and the `AudioMixer` and does the same from the current position.
  - **Speeds:** audio sounds only at **1× and 2×**. At 1× the mix samples are queued as they are. At 2× twice as many timeline samples are mixed and one of every two is taken (integer decimation, no interpolation), with the pitch one octave up; the clock advances 29,400 ticks per output frame. At any other speed (**4×, reverse**, and 0.5× if exposed in the future) `SystemPlaybackClock` keeps the clock with the correct speed and direction and the audio is **silent**: it stops, discards the queue and queues nothing until back at 1× or 2×. `IPlaybackClock.Speed` stays an `int`; no rational speed type is added. The J/K/L UI keeps using ±1, ±2 and ±4. Changing speed is equivalent to a `Start` from the current position.
- **Why:** audio is already normalized to 48 kHz stereo float (D-022/D-023), so the engine only has to clip, queue and count samples; using the device as master clock is what D-021 asks for and keeps the video from running ahead or behind. Freezing the clock on an underrun puts keeping sync and not losing audio above carrying on at any cost; 1024×4 gives ~100 ms of total latency, low enough for the preview and tolerant of decoding on the reference i5. Limiting audio to 1× and 2× avoids resampling, time-stretch and reverse decoder seeks without affecting preview navigation, which keeps working at any speed with the system clock.
- **Discarded:** pitch-preserving time-stretch (phase vocoder, too heavy for the preview), playing audio at 0.5×/4×/reverse with interpolation or reversed windows (complexity and constant seeks; silence with a correct clock is preferred), using `AL_PITCH` for speed (decouples the real sample advance from the clock), mixing on the UI thread, inserting silence and skipping audio on an underrun (desyncs or loses content), 2048×3 buffers (128 ms of queue, more latency for recording voice-over in 5f) and touching OpenAL from several threads.
- **Known risks:** the exact value of `AL_SAMPLE_OFFSET` and the device latency may vary between PipeWire, PulseAudio and Windows; if manual testing measures a systematic offset larger than one frame, a constant compensation will be added in a later revision. On an underrun the video freezes briefly because the clock is the audio; if it bothers in practice, inserting silence can be reconsidered in a later decision. Reverse and 4× have no audio by design (only silence with a correct clock). The engine tests use a fake output that simulates buffers, offset and source state; the real OpenAL output has a smoke test with silent buffers (source, offset and queue), but listening and real sync are tested by hand on the laptop.

## D-026 — Audio defect in `ReadAt`: discarded blocks, per-block seeks and pre-roll

- **Date:** 2026-12-21 (phase 5d fix)
- **Defect:** with real audio (the AAC from the OBS `.mp4` and an MP3 generated with ffmpeg), `AudioMixer` in 1024 blocks and `ReadAt` in 1024 blocks diverged from the sequential read and from the ffmpeg reference from second 1024, with a maximum of 0.316. Preview playback used 1024 blocks, so it sounded wrong.
- **Cause:** `ReadAt` returned blocks of up to 2048 samples, but the mixer asked for 1024 and discarded half the block. The next `ReadAt` fell behind `_bufferStart`, forced a `Seek` to the start of each AAC packet, and the first decoded frame lost the overlap with the previous frame. With MP3, in addition, the first packet carries `AV_PKT_DATA_SKIP_SAMPLES` (1105 samples) and the decoder did not adjust the PTS of the partial frame: the first frame was discarded and everything after was shifted.
- **Fix (in `FFmpegAudioDecoder`, without changing `AudioMixer`):**
  - **Last block cache:** `ReadBlock` keeps the returned block (`_lastBlock`, `_lastBlockStart`). `ReadAt` serves from it any request that starts inside the block (returning the remainder from the requested offset) and `Seek` invalidates it. Sequential reads in 1024 blocks no longer discard half or seek backwards.
  - **Seek pre-roll:** `SeekPreRollFrames = 48000` (1 s). `Seek` searches with `AVSEEK_FLAG_BACKWARD` to `max(0, target - pre-roll)`, decodes forward and `AppendAnchored` discards what precedes the target. One second of pre-roll covers the AAC overlap, the MP3 bit reservoir and the Vorbis/Opus overlap. At `target = 0` the timestamp is sought one tick earlier so the first packet with skip is not lost.
  - **Skip samples:** packets with `AV_PKT_DATA_SKIP_SAMPLES` are recorded by PTS, and the decoded frame's PTS is shifted by the given amount before anchoring it. This way the MP3 start matches `ffmpeg`'s and the first frame is not lost.
- **Verification:** against the ffmpeg reference, `ReadNext`, `ReadAt` in 1024 and 2048 blocks and `AudioMixer` in 1024 blocks match with a maximum difference of **0** on the OBS AAC (10 s and 18 s) and on AAC/MP3 generated for the tests; seeks to packet boundaries and between packets also match (the AAC fixture is generated with `-aac_pns 0` because PNS uses random decoder state and a seek does not reproduce the same noise sequence; with PNS the difference is ~1e-5, ~-100 dB).
- **New tests:** `AudioCompressedTests` (8 cases) with a fixture that generates real AAC and MP3 with the system `ffmpeg` and their `f32le` references: `ReadAt` 1024/2048 vs sequential and reference, `AudioMixer` 1024 vs reference, and seeks at packet boundaries and between packets vs the reference from that position. Total: 448 passing.
- **Discarded:** changing `AudioMixer` to request 2048 blocks (does not fix isolated seeks and ties the mixer to the decoder's internal size), seeking directly to the target packet (codecs with inter-frame state do not give the exact samples without decoding earlier ones) and tolerating mix differences (the goal is bit exactness).

## D-003 — Audio with OpenAL Soft (Silk.NET.OpenAL)

- **Date:** 2026-12-19
- **Decision:** OpenAL Soft to play, mix and capture the microphone.
- **Why:** it is cross-platform, has input capture and on Linux runs on top of PipeWire or PulseAudio.
- **Discarded (for now):** PortAudio, miniaudio and NAudio (the last one Windows only). If OpenAL has real problems with capture latency or synchronization, the change is proposed here before making it.

## D-004 — Licenses

- **Date:** 2026-12-19 (completed in phase 0)
- **Decision:** all dependencies are MIT, Apache 2.0, BSD or dynamically linked LGPL. None forces Lienzo's code to be opened as long as no GPL binaries are redistributed with the app.
- **Detail per dependency:**
  - Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent: **MIT**. Avalonia.Fonts.Inter includes the Inter font (**SIL OFL 1.1**: it can be redistributed, it cannot be sold on its own).
  - CommunityToolkit.Mvvm: **MIT**.
  - SkiaSharp: **MIT**; native Skia is **BSD-3**.
  - Svg.Skia: **MIT**.
  - Magick.NET-Q8-AnyCPU: **Apache 2.0**. It brings native ImageMagick (ImageMagick license, compatible with Apache 2.0) with its delegates compiled in (libheif, libraw, libjxl, libwebp, etc., each with its own license: several LGPL). Before publishing a package, the Magick.Native license notice has to be copied to `docs/` or the installer.
  - FFmpeg.AutoGen: **LGPL 3.0** _(MIT since the version used now, D-044)_. It is a separate assembly used unmodified, so the app can have another license.
  - System FFmpeg (Mint): Ubuntu's build is **GPL** (`--enable-gpl`, libx264, libx265). Using it on the user's machine is no problem: we do not redistribute it. The `ffmpeg` executable is run as a separate process (not linking). **If the FFmpeg DLLs or `.so` files are ever redistributed** (Windows, AppImage), they have to be an **LGPL** build (without libx264/libx265); the GPL ffmpeg can be offered as a separate download, or the one the user has installed can be used.
  - Silk.NET.OpenAL: **MIT**. OpenAL Soft (system on Linux; `Silk.NET.OpenAL.Soft.Native` 1.23.1 on Windows, phase 5): **LGPL 2.0 or later**, dynamically linked.
  - xUnit v3: **Apache 2.0**, tests only (not distributed).

---

## Verified package versions

Queried on nuget.org on **2026-12-19** (`api.nuget.org/v3-flatcontainer/<package>/index.json`). Versions are pinned in a single place, `Directory.Packages.props` (central package management).

| Package | Version | License | Verified on |
|---------|---------|---------|-------------|
| Avalonia (+ Desktop, Themes.Fluent, Fonts.Inter) | 12.2.2 | MIT (Inter: OFL 1.1) | 2026-12-19 |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | 2026-12-19 |
| SkiaSharp (+ NativeAssets.Linux) | **3.119.4** (the latest is 4.159.0; see D-005) | MIT | 2026-12-19 |
| Magick.NET (**Q8** variant, AnyCPU) | 15.1.2 | Apache 2.0 | 2026-12-19 |
| Svg.Skia | **5.1.1** (the latest is 5.2.5; see D-005) | MIT | 2026-12-19 |
| FFmpeg.AutoGen | **6.1.0.1** (matches the system FFmpeg 6.1.1) | LGPL 3.0 | 2026-12-19 |
| Silk.NET.OpenAL (+ system OpenAL Soft 1.23.1) | 2.23.0 | MIT (OpenAL Soft: LGPL 2.0+) | 2026-12-19 |
| xUnit (xunit.v3) | 4.0.4 | Apache 2.0 | 2026-12-19 |

## D-005 — SkiaSharp pinned to Avalonia's version (3.119.4) and Svg.Skia 5.1.1

- **Date:** 2026-12-19
- **Decision:** SkiaSharp is pinned to **3.119.4**, the version `Avalonia.Skia` 12.2.2 depends on, with transitive pinning enabled. Svg.Skia is used at version **5.1.1**, the last one that depends on SkiaSharp 3.x (5.2.0 onwards asks for SkiaSharp 4.x).
- **Why:** CLAUDE.md asks for the same Skia as Avalonia, and SkiaSharp 4 changes the native binary and the API. Mixing versions would force Avalonia to run with a SkiaSharp it was not compiled against. The `Vector.Tests/EnvironmentTests` test checks that Svg.Skia 5.1.1 renders with 3.119.4.
- **Discarded:** SkiaSharp 4.159.0 with Svg.Skia 5.2.5 (breaks compatibility with Avalonia 12.2.2).
- **Revisit:** when an Avalonia that depends on SkiaSharp 4 comes out, upgrade both together.

## D-006 — Magick.NET in the Q8 variant

- **Date:** 2026-12-19
- **Decision:** `Magick.NET-Q8-AnyCPU`.
- **Why:** internally the app works with 8-bit-per-channel `SKBitmap`, so Q16 depth would not be used. Q8 uses half the memory per pixel in Magick: with a 24 MP photo and 12 GB of RAM, it matters.
- **Discarded:** Q16 and Q16-HDRI (twice the memory, with no benefit in the 8-bit pipeline). If 16-bit editing is wanted later, this would have to be revisited together with the internal format.
- **Checked:** Magick.NET reads HEIC but **does not write it** (the spec does not ask to export HEIC either). It declares reading of DNG, CR2 and NEF.

## D-007 — Tests with xUnit v3 on Microsoft.Testing.Platform

- **Date:** 2026-12-19
- **Decision:** xunit.v3 4.0.4, with the Microsoft.Testing.Platform runner enabled in `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`). Run with `dotnet test --solution Pixelsaurr.sln` (or `./build.sh test`).
- **Why:** the .NET 10 SDK no longer allows VSTest mode with the current xUnit v3 packages (`dotnet test` fails with "Testing with VSTest target is no longer supported"). With MTP, `Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` are not needed.
- **Discarded:** xUnit 2.9.3 (in maintenance, the new line is v3).

## D-008 — Common build configuration

- **Date:** 2026-12-19
- **Decision:** `Directory.Build.props` sets net10.0, `Nullable`, `latest-recommended` analyzers, code style in build and **warnings as errors**. `Directory.Packages.props` centralizes NuGet versions. `global.json` pins SDK 10.0.1xx with `rollForward: latestFeature`.
- **Why:** starting with zero warnings is much cheaper than cleaning them up later, and versions in a single place avoid mixes like the one in D-005.

## D-009 — Startup and memory: ReadyToRun and deferred loading of the heavy parts

- **Date:** 2026-12-19 (before phase 1, at Mini's request)
- **How it is measured:** `tools/measure.sh [binary] [runs]`. It launches the app, measures the time until the window appears (with `wmctrl`), waits 5 s at idle and reads `Rss`, `Pss` and `Anonymous` from `/proc/<pid>/smaps_rollup`. It also lists which heavy native libraries ended up mapped (Magick, libav*, OpenAL, GL). Always in Release and on the published executable.
- **Baseline (empty phase 0 window, Release without publishing, JIT):** window in ~1.35 s; RSS 175 MB; PSS 87 MB; anonymous memory 50 MB.
- **What was tried and what it gave:**

  | Variant (empty window) | Window | RSS | PSS | Anonymous |
  |---|---|---|---|---|
  | Baseline (JIT) | ~1.35 s | 175 MB | 87 MB | 50 MB |
  | Non-concurrent GC (`DOTNET_gcConcurrent=0`) | ~1.3 s | 175 MB | 87 MB | 50 MB |
  | 4 MB gen0 (`DOTNET_GCgen0size`) | ~1.4 s | 175 MB | 87 MB | 50 MB |
  | No dynamic PGO (`DOTNET_TieredPGO=0`) | ~1.3 s | 174 MB | 87 MB | 50 MB |
  | No W^X (`DOTNET_EnableWriteXorExecute=0`) | ~1.4 s | 175 MB | 87 MB | 67 MB |
  | `MALLOC_ARENA_MAX=2` (with R2R) | ~0.75 s | 167 MB | 80 MB | 36 MB |
  | **ReadyToRun** (system runtime) | **~0.75 s** | **168 MB** | **80 MB** | **36 MB** |
  | ReadyToRun self-contained | ~0.78 s | 168 MB | 104 MB | 36 MB |

- **Decision:**
  - `PublishReadyToRun=true` when publishing with a RID (`./build.sh publish`). It is the only measurable improvement: startup drops 45% and anonymous memory from 50 to 36 MB, because the JIT compiles much less at startup.
  - The GC is explicit in the `.csproj` but with the default values: Workstation (`ServerGarbageCollection=false`), concurrent (`ConcurrentGarbageCollection=true`) and tiered compilation on. No GC variant moved more than 1 MB, because the managed heap at idle is small. Concurrent GC is kept because it reduces gen2 pauses when there are large images in memory.
  - **Magick.NET, FFmpeg and OpenAL are not loaded at startup.** FFmpeg is loaded on the first `FFmpegLibraries.EnsureLoaded()` (when analyzing or decoding a media file). OpenAL is loaded the first time devices are listed (when opening Settings). Magick.NET is not used in the app yet (phase 2). `tools/measure.sh` checks it: at idle only the GL libraries appear.
- **Where the rest comes from:** RSS includes shared pages that are not a real cost of Lienzo. The largest are Mesa's `libLLVM` (40 MB of RSS, ~12 MB of PSS, loaded by the GL driver), `System.Private.CoreLib` and `libcoreclr`. That is why, besides RSS, **PSS** is reported, which splits shared pages among the processes that use them. The self-contained build has more PSS because its runtime is not shared with other .NET apps.
- **Discarded:**
  - Software rendering (without GL): it would save the Mesa libraries, but the 24 MP canvas and the timeline need the GPU.
  - Assembly trimming: risky with Avalonia's reflection bindings (the localizer's `ReflectionBinding`). To be reassessed in phase 7.
  - `InvariantGlobalization`: ICU is needed to format numbers and dates in Spanish and English.
- **At the close of phase 1** (full shell, self-contained with R2R): window in ~0.83 s; RSS ~181 MB; PSS ~122 MB. With the system runtime: ~0.9 s; RSS 180 MB; PSS 96 MB. There is room with respect to 200 MB, but not much: it has to be measured in every phase (table in `PROGRESS.md`).

## D-010 — Core model: own buffers, commands and history with limits

- **Date:** 2026-12-19 (phase 1)
- **Decision:**
  - `Lienzo.Core` depends on neither Skia nor Magick. Layer pixels are an own `PixelBuffer` (premultiplied BGRA, no padding between rows), which matches Skia's native N32 format on x64. Imaging can wrap it without copying. The PNG encoding of the project format comes in through the `IRasterCodec` interface, implemented by `Lienzo.Imaging.SkiaRasterCodec`.
  - Vector geometry is stored as SVG path data (text). Phase 3 converts it to `SKPath` in `Lienzo.Vector`.
  - Undo and redo: `IUndoableCommand` (with `EstimatedBytes`) plus `UndoHistory`, with step and memory limits (100 steps or 1 GB by default), also applied when Settings change with documents open. When trimming is needed the oldest commands are discarded (and disposed if `IDisposable`); the last command is always kept. Consecutive changes of the same property are merged into one step (`IMergeableCommand`), unless there is a save point in between. The "modified" state is computed from the identity of the command that was on top when saving. `CaptureSavePoint()` allows saving in the background without losing the modified mark if the user edits while saving.
  - Each command's description is a **resource key**, not a text, so that "Undo: …" changes language along with the interface.
- **Discarded:** a history of whole-document snapshots (uses too much memory with 24 MP images) and using `SKBitmap` directly in Core (it would break the rule that Core is tested without native libraries).

## D-011 — `.lienzo` format version 1

- **Date:** 2026-12-19 (phase 1)
- **Decision:** zip with `manifest.json` (`format: "lienzo"`, `formatVersion: 1`, `appVersion`, `kind`, `id`, `title` and the content of the document type), `layers/<id>.png` not recompressed (`NoCompression`, since the PNG is already compressed) and `media/<id>.<ext>` for embedded voice recordings. External video and audio are **referenced**: the absolute path and the path relative to the project folder are stored. On opening, the absolute one is used and, if it does not exist, the relative one, so a project moved together with its media keeps working. Missing ones stay in `VideoDocument.MissingMedia` for the relink dialog (phase 4).
  - The manifest is read in two steps: first only `format` and `formatVersion`, so a file from a newer version fails with a clear error (`UnsupportedVersion`) and not with a JSON error.
  - JSON with source generation (`JsonSerializerContext`): no reflection, faster startup and compatible with a future assembly trimming.
  - **Two-stage saving:** `CreateSnapshot()` copies the state on the UI thread (including the pixel buffers). Then `SaveAsync()` encodes, compresses and writes in the background to a temporary file, which replaces the target at the end with `File.Move` (atomic on the same file system). If it fails, the previous file stays intact (there is a test that checks it).
  - Read errors are `ProjectFormatException` with a code (`NotAProject`, `CorruptManifest`, `UnsupportedVersion`, `MissingResource`, `CorruptResource`), which the UI translates into a clear message in the chosen language.
- **Noted risk:** copying the pixels for the snapshot briefly doubles the layer memory (with a 24 MP layer that is ~96 MB extra while saving). If it bothers in phase 2, move to copy-on-write buffers.

## D-012 — Autosave with a per-session lock

- **Date:** 2026-12-19 (phase 1)
- **Decision:** each instance creates `autosave/<date>-<pid>-<id>/` inside the state folder (`$XDG_STATE_HOME/lienzo` or `~/.local/state/lienzo`; on Windows, `%LOCALAPPDATA%\Lienzo\state`). The folder has a `session.lock` opened with `FileShare.None` while the process lives (on Linux, .NET implements it with `flock`, which the kernel releases if the process dies). Every N seconds (60 by default; 0 disables it) each modified document that changed since the last autosave is saved, with the same serializer as a normal save and a `.json` next to it with the title, type and original path. A clean exit deletes the session folder. On startup, every folder whose lock can be taken belongs to a crashed session, and recovering its documents is offered. If the user closes the dialog without deciding, nothing is deleted.
- **Why:** it distinguishes between "another Lienzo window open" and "Lienzo crashed" without PID files or heuristics. In addition, saving in the same format avoids a second format to maintain.
- **Discarded:** autosaving next to the original file (clutters the user's folders and fails with never-saved documents) and saving in the cache (can be deleted without notice).

## D-013 — Shell: languages, shortcuts, dialogs and decoding behind interfaces

- **Date:** 2026-12-19 (phase 1)
- **Note:** the neutral and default language is replaced by D-029; the rest still applies.
- **Decisions:**
  - **Languages:** `Resources/Strings.resx` (Spanish, neutral language: `NeutralLanguage=es`) and `Strings.en.resx` (satellite assembly). In XAML `{l:Tr Key}` is used, an extension that creates a binding to the `Localizer` indexer. When the language is changed in Settings, the whole interface updates without restarting. Tests: both languages have the same keys and the same `{0}` placeholders, and every key used in the code exists.
  - **Shortcuts:** `ShortcutCatalog` is the single source for the `KeyBinding`s, the gestures shown in the menu and the shortcuts panel (F1). Switching tabs is Ctrl+PageDown / Ctrl+PageUp, because Ctrl+Tab is consumed by focus navigation.
  - **Dialogs:** ViewModels only know `IDialogService`. The real implementation uses Avalonia windows and the system file picker (GTK portal on Mint). This allows testing the whole flow of opening, saving, closing with changes and recovering without UI (`tests/Pixelsaurr.App.Tests`).
  - **Errors:** `Dispatcher.UIThread.UnhandledException` logs to `~/.local/state/lienzo/logs/lienzo.log`, shows a message and the app keeps running. It has already been checked live with a real XAML error.
  - **Media (D-002):** `IMediaBackend` (analyze a file and open an `IVideoDecoder` with precise seek and scaling to BGRA) separates the app from FFmpeg. The only implementation, `FFmpegMediaBackend`, lives in `Lienzo.Media/FFmpeg/`. Errors come out as `MediaException` with a code.
  - **Audio device list:** minimal interop with `alcGetString` (output, capture and defaults) on the same `libopenal` that Silk.NET uses. Silk.NET's enumeration extension does not list capture devices, and the microphone is the priority of phase 5. No package was added.

## D-014 — Isolated UI tests and GPU verification

- **Date:** 2026-12-19 (start of phase 2, at Mini's request)
- **Decision:** every interactive test runs on its own display with `tools/run-isolated.sh`. By default it uses Xvfb, with xdotool for input and `ffmpeg -f x11grab` for captures. For what needs a GPU, gamescope with the `headless` backend is used: it brings up its own Xwayland that renders with the real GPU (iris), with no window on Mini's desktop. The app runs with temporary HOME, XDG_* and XDG_RUNTIME_DIR and with a private session D-Bus, so portals, the keyring and file dialogs do not touch the real session.
- **GPU:** the app reports the real backend from inside a frame (`RenderProbe`: an `ICustomDrawOperation` that asks for `ISkiaSharpApiLeaseFeature`; if there is a `GRContext`, it reads `GL_RENDERER` from the GL context). It writes it to the log, shows it in Settings → "Rendering", and `lienzo --render-info` prints it and exits. Result on 2026-12-19: **`GPU · OpenGL · Mesa Intel(R) UHD Graphics 620 (KBL GT2) · 4.6 (Core Profile) Mesa 25.2.8`** on the GPU display (GLX over DRI3, the same path Cinnamon's Xorg uses). On Xvfb it says `Software · Skia raster`, as expected: Avalonia does not use llvmpipe, it falls straight back to Skia's rasterizer.
- **Discarded:** Xephyr with glamor (opens a window on Mini's desktop) and Xorg with the dummy driver (has no GPU and needs privileges).

## D-015 — Raster editor: contiguous buffers, tiles for changes and a background display cache

- **Date:** 2026-12-19 (phase 2a)
- **Storage:** each layer is still a contiguous `PixelBuffer` (premultiplied BGRA) the size of the canvas. The grid of 256 × 256 tiles (`TileGrid`) is the unit for:
  - **Paint undo:** `PixelEditRecorder` copies a tile the first time an edit touches it, and `PixelEditCommand` stores only those tiles, before and after. A stroke on a 24 MP photo that crosses 4 tiles takes 2 MB of history, not 96 MB (test `Paint_undo_on_a_24_megapixel_layer_stores_only_touched_tiles`).
  - **Operations that change the whole stack** (merge, flatten, rotate, flip, resize, canvas size and crop in 2b): they create **new** layers and `ReplaceLayersCommand` swaps the lists. Undo copies nothing.
  - **Display:** `CompositeTileCache` keeps one `SKImage` per tile with the composition of the layers. Invalidated tiles are recomposited on a background thread (visible ones first, in batches of 16 and in parallel) while the old tile keeps being drawn. That is why moving an opacity slider or painting never blocks the UI. The cache is owned by the document's ViewModel (`RasterDisplay`), so it survives switching tabs.
- **Composition:** with Skia's blend modes (`SrcOver`, `Multiply`, `Screen`, `Overlay`, `Darken`, `Lighten`), which implement the W3C Compositing separable formulas in premultiplied alpha; the layer opacity scales the source. The tests compare against hand-computed values (opaque, 50% opacity and both translucent) with ±1 tolerance for 8-bit rounding.
- **On-screen canvas:** `RasterCanvas` is a control with an `ICustomDrawOperation` that draws with Avalonia's `SKCanvas` (iris GPU on the reference hardware, D-014). It uses nearest-neighbour sampling from 100% zoom (sharp pixels) and linear with mipmaps below. The checkerboard background is a shader in screen space. The rulers are a separate control that follows the `Viewport`.
- **Opening:** JPEG, PNG, WebP, BMP, GIF and ICO are decoded with **Skia** (24 MP in ~0.26 s against ~0.75 s with Magick) and converted to sRGB on decoding. The EXIF orientation is applied to the pixels. EXIF and XMP are read with an own container reader (`MetadataReader`), so opening those formats **does not load Magick.NET** (~30 MB less PSS). Everything else (TIFF, HEIC/HEIF, AVIF, PSD, RAW, and whatever Skia rejects) goes through Magick, which converts to sRGB if there is an ICC profile. From PSD the layers Magick exposes are taken (name, offset, visibility and mode); if it exposes none, it is opened flattened with a notice. Animated GIF/WebP and multi-page TIFF open the first frame with a notice. Errors are `ImageException` with a code (missing delegate, damaged, too large, etc.) and are shown translated.
- **SVG in phase 2:** opening an SVG asks for the size and rasterizes it with Svg.Skia. In phase 3, SVG moves to open in the vector editor and this remains as "open as image".
- **Export:** with Magick.NET (PNG, JPEG, lossy or lossless WebP, AVIF, TIFF with ZIP, BMP and ICO up to 256 px), written to a temporary file and then renamed. JPEG fills transparency with white (with a notice in the dialog). "Keep metadata" writes the source EXIF and XMP, with orientation set to 1 because the pixels are already upright. The source ICC is not kept: the pixels are already sRGB.
- **Resize:** with Magick (Lanczos, Catmull-Rom, bilinear or nearest), which weighs by alpha. It is the slowest operation: ~2.5 s for 24 MP → 12 MP with Lanczos, always in the background and cancellable.
- **Discarded:**
  - Layers in sparse tiles (Krita style): saves memory on nearly empty layers, but complicates filters, Skia and Magick. To be revisited if memory with many layers becomes a problem.
  - Blending modes in own C#: slower than Skia and no accuracy advantage.
  - Compositing on the UI thread: it froze when moving sliders with 24 MP.
- **Known cost:** with a 24 MP photo open, the display cache duplicates the layer on the CPU (96 MB). For phase 7 it remains to evaluate uploading the tiles to textures and freeing the CPU copy (this requires releasing the textures on the render thread).

## D-016 — Raster tools: stroke mask, selection as outline + mask, adjustments with Skia filters

- **Date:** 2026-12-19 (phase 2b)
- **Painting (`PaintStroke`):** brush, eraser, shapes, text and bucket accumulate coverage in an 8-bit mask the size of the image (each dab writes the **maximum**, it does not add). Then only the touched rectangle is recomposed: `before ⊕ color × coverage × opacity × selection`. This way the stroke opacity is a ceiling and does not "build up" when going over it, as in well-known editors. The "before" is the tiles the `PixelEditRecorder` already keeps for undo: there is no second copy. Brush dabs are computed in C# (circle with soft falloff according to hardness, spacing of 12% of the diameter); shapes and text are drawn with Skia on the mask. Measured: 3 ms per pointer move with 24 MP.
- **Selection (`RasterSelection`):** the outline (SVG path) and an 8-bit mask with anti-aliased edges rasterized by Skia are stored. Add, subtract, intersect, invert and move are `SKPath` booleans on the outline, and the mask is rasterized again. It is immutable: undo (`SetSelectionCommand`) only swaps references. The mask limits painting, fill, clearing and adjustments.
- **Move:** the whole layer is previewed with an offset in `LayerState` (the compositor draws the shifted layer, without copying pixels) and on release the new layer is created with `ReplaceLayersCommand`. With a selection, on release the selection is cut and pasted; during the drag only the outline moves.
- **Adjustments:** the tone ones are Skia color filters (per-channel tables or color matrix, which Skia applies to unpremultiplied color); blur and sharpen use Skia's Gaussian blur (with extended, not transparent, edges). They are processed in 128-row bands in parallel and cancellation is checked between bands. The live preview writes into the layer from a copy of the region; if the slider moves, the pass in progress is cancelled and recomputed with the latest value. Cancel restores the copy and OK builds the undo with `PixelEditCommand.FromRegion` from that same copy.
- **New dependency: `Avalonia.Controls.ColorPicker` 12.2.2** (MIT, official Avalonia package, same version as the rest). It avoids writing an own color picker.
- **Tool keys:** the canvas receives them when it has focus and, if not, the window forwards them to the active raster document, unless focus is in a text field. They are not window `KeyBinding`s because they are single letters.
- **Discarded:**
  - Painting directly on the layer with `SrcOver` per dab: opacity accumulates and soft edges harden.
  - Previewing adjustments on a reduced version: faster, but does not show the real result at 100%, and the full version already responds in 0.1–0.2 s with 24 MP.
  - Editing text after rasterizing it (live text layer): left as a future improvement; for now text is rasterized when the dialog is accepted, with undo.

## D-017 — Memory with large photos: where it comes from and the copy that is removed

**Breakdown** with a 24 MP photo (6000 × 4000) open, measured with `BREAKDOWN=1 tools/measure.sh` (`LIENZO_MEMORY_PROBE` probe, off by default). At idle, with no documents, PSS is 120 MB. On opening the photo, before this change, it went up by +218 MB:

| Part | Size | What it is |
|---|---|---|
| Layer pixels | 92 MB | The premultiplied BGRA `PixelBuffer`. It is the document: it cannot be freed. |
| Composition cache (display tiles) | 91 MB | A composited copy of the whole image, in 256 × 256 `SKImage`s. |
| Skia resource cache on the GPU | 27 MB | Textures of the visible tiles. With integrated graphics they live in RAM: about 20 MB show up as driver mappings. |
| Rest | ~8 MB | Managed heap, decoder malloc arenas and UI structures. |

**What was ruled out as a suspect:** no Magick or Skia buffers stay alive after opening. A JPEG is decoded with `SKCodec` straight into the layer buffer, with no intermediate copy, and Magick is not even loaded. When opening with Magick (PSD, HEIC…), the returned array is copied into an own buffer and is left to the GC.

**Change:** when there is a single visible layer, with 100% opacity, no offset and the size of the canvas, the composition over a transparent background is the layer itself. That holds for any blend mode, because with an alpha-0 background all the formulas give the source color. In that case, the display tiles are `SKImage`s that point to the layer's memory, without copying it. For that, `PixelBuffer`s of 1 MB or more are allocated on the *pinned object heap* (`GC.AllocateArray(pinned: true)`), so they never move. A shared tile shows the current content of the layer, and after painting a new `SKImage` is created (without copying), so that Skia uploads a new texture.

**Result:** with a 24 MP photo, PSS drops from 342 to ~250 MB (−92 MB) and the composition cache goes to 0. With several visible layers the cache is still needed. With 24 MP and 3 layers, PSS is ~545 MB: 3 layers × 92 MB + 91 MB of cache + 27 MB of GPU + about 19 MB of `.lienzo` PNG waiting for the next generation 2 GC.

**Alternatives discarded for now:**
- **Compositing on the GPU** (one texture per layer): it would save the cache with several layers too, but it changes the whole render path and depends on the driver. To be revisited in phase 7 if needed.
- **Compressing off-screen tiles:** more CPU on every pan.

## D-018 — Illustration: own scene with a matrix per node, immutable geometry and `SKPicture`

**What was decided:**
- **Model in `Lienzo.Core.Vector`, without Skia.** It is a tree of groups and shapes. Each node stores its `Matrix2D` (SVG `a b c d e f` convention).
- **Geometry is an immutable record** (rectangle, ellipse, line, polygon, cubic Bézier path, text, image) in local coordinates. Moving, scaling and rotating change only the matrix; booleans and "convert to path" do bake the matrix into the geometry.
- **Gradients use units relative to the box (0..1)**, like `objectBoundingBox` in SVG. This way they survive size changes and export directly.
- **Undo:** `SceneEdit` captures the previous state of the touched nodes (and the children of the groups that change). On mouse release it commits a single `CompositeCommand`, so a drag is one step. Esc reverts without leaving anything in the history.
- **Rendering:** the scene is recorded into an `SKPicture` on the UI thread. While dragging, the moving nodes are recorded into a second "live" picture, and the rest is not recorded again. The `SKPath` of each geometry is cached with a `ConditionalWeakTable`.
- **Click selection:** the fill contains the point, or the real stroke outline contains it (`GetFillPath`) plus a band of 4 screen px divided by the zoom. An object with no fill is picked only by its stroke.
- **Format:** manifest version 2, with the whole scene and the placed images in `images/`. The v1 "shape" entries (a skeleton that never had an editor) are no longer read.

**Discarded alternatives:**
- **Storing `SKPath` directly in the model:** ties Core to Skia and cannot be serialized stably.
- **Baking transforms into the geometry:** loses the editable rounded rectangle and accumulates error with each rotation.
- **Redrawing everything on every move without pictures:** with 2000 objects it costs more. Measured in 3b: recording the whole scene takes ~5 ms (after caching fonts, see D-019) and each frame only replays the pictures.

## D-019 — Illustration 3b: own SVG, booleans, caches and virtualized object list

**What was decided:**
- **Own SVG importer** (`SvgImporter`, on `System.Xml` and `SKPath.ParseSvgPathData`) instead of Svg.Skia. Svg.Skia turns the SVG into an `SKPicture` (a drawing), not into objects: there are no editable rectangles, texts or gradients. The own importer creates scene objects: rect, circle/ellipse, line, polyline/polygon, path, text/tspan, image, g/svg/use/symbol, gradients (with `href` and `userSpaceOnUse` converted to box units), simple CSS (tag, `.class`, `#id`) and transforms. What it does not understand (filters, masks, clips, complex CSS selectors) it skips with a warning, it never fails. The XML is read without DTD and without resolving external entities. Svg.Skia is still in use for "Open SVG as image" in the raster editor.
- **Own SVG exporter** that writes XML by hand instead of `SKSvgCanvas`. `SKSvgCanvas` writes what is drawn: text comes out as glyphs or with attributes that are lost, gradients are repeated per object and there are no groups. The own one writes `<rect>`, `<ellipse>`, `<path>`, `<text>` (with `xml:space` and `text-anchor`), `<g>` with its `transform` and gradients in `objectBoundingBox`, so the file opens editable again in Lienzo, Inkscape or a browser. Images are embedded as data URIs.
- **PDF with `SKDocument.CreatePdf`:** Skia embeds a subset of each font used (`/FontFile2`). "Convert text to paths" draws the glyph outlines in SVG and PDF.
- **Units:** 1 document unit = 1 pt = 1 SVG px. On import, mm/cm/in are converted to pt, and if the `viewBox` does not match the size it is scaled with uniform "meet".
- **Booleans** with `SKPath.Op` in world coordinates; the result is brought into the local space of the parent of the bottom-most shape. The style is that of the bottom shape in subtraction (as in Illustrator: what remains is that shape) and that of the top one in the rest. The conics of 90° or less that Skia returns are turned into **one** cubic (k = 4w/(3(1+w))), not several quadratics; otherwise an exclusion of two ellipses gave ~100 nodes.
- **Pencil:** the points are fitted with Schneider's algorithm (cubics with Newton reparameterization). The tolerance goes from 0.5 to 8.5 screen px according to smoothing, and is divided by the zoom.
- **Caches for the large scene:** `TextLayout` caches `SKTypeface`s by family and style (finding a font with fontconfig costs milliseconds; with 100 texts, recording the scene went from 5 to 415 ms). `GeometryBuilder.LocalBounds` caches the box of each immutable geometry with a `ConditionalWeakTable`.
- **Virtualized object list:** the layer and object tree is now a virtualized `ListBox` with flat rows (indent by depth and expand arrow), built from the same hierarchical model. Avalonia's `TreeView` does not virtualize: with 2000 objects it created the controls of all 2000 rows (~170 KB each), and the test scene took 535 MB of PSS. With the list it takes 166 MB, and the managed heap dropped from 354 to 17 MB.

**Discarded alternatives:**
- **Svg.Skia for importing:** no editable objects (see above).
- **`SKSvgCanvas` for exporting:** no editable text or structure.
- **Booleans with a clipping library (Clipper2):** it works with polygons, so it loses the curves. `SKPath.Op` keeps them.
- **Baking a gradient when converting a rotated shape to a path:** the gradient stays in units of the new (axis-aligned) box, so on a rotated and converted shape the gradient may look different. It is accepted, as in other editors; the colors are kept.

## D-027 — Level changes do not restart the audio

- **Date:** 2026-12-21
- **Decision:** if a new `AudioTimeline` has the same clips in the same places (`HasSameLayout`) and only volume, mute, solo or fades change, `AudioPlaybackClock` does not empty the queue or recreate the mixer: `AudioMixer.UpdateLevels` picks them up in the next buffer and keeps the decoders open. The change is heard after the queue delay (up to 4 × 1024 samples, about 85 ms). Any change of clips still restarts as in D-025.
- **Why:** dragging a slider sends many timelines per second; restarting on each one cut the audio and reopened the decoders (with 1 s of pre-roll in AAC and MP3, D-026).
- **Discarded:** applying the value only on releasing the slider (it is not heard while adjusting).

## D-028 — Windows 11 as a first-class platform

- **Date:** 2026-12-21
- **Decision:** the same code and the same solution build and pass the tests on Windows 11 and on Linux.
  - **OpenAL:** Windows uses OpenAL Soft from `Silk.NET.OpenAL.Soft.Native` 1.23.1 (`soft_oal.dll`, LGPL, dynamically linked, D-004). The reference is conditional on building on Windows: the package also brings `libopenal.so`, which on Linux would shadow the system one.
  - **Tests without real audio on Windows:** `tests/alsoft.ini` (`drivers = null,`) is copied next to each test executable. Playback goes to the silent "null" backend and capture still enumerates microphones with WASAPI. The `OpenALTests` tests that open a device check first that the output is "No Output" and fail without opening anything if it is not. On Linux the tests keep using the system output, as before (with silent buffers).
  - **Paths:** unchanged; `AppPaths` already used `%LOCALAPPDATA%\Lienzo\cache`, `%LOCALAPPDATA%\Lienzo\state` (autosave and logs) and `%APPDATA%\Lienzo` (settings).
  - **Scripts:** `build.ps1` has the same commands as `build.sh`; `tools\fetch-ffmpeg.ps1` has now been run and its SHA-256 was verified (this updates the note in D-002).
  - **Line endings:** `.gitattributes` forces LF in the working tree (except `*.ps1`), so that a clone on Windows with `core.autocrlf=true` does not break the `.sh` files.
  - **Timer resolution:** Windows rounds every wait up to the 15.6 ms tick (a 5 ms wait took 15 and a 20 ms one, 31), so the audio position advanced in jumps of up to 47 ms and the preview skipped frames (the playback test failed in 8 of 20 runs). `PreviewPlayer` asks for 1 ms ticks with `timeBeginPeriod` (`TimerResolution`) only while playing; with that the jumps drop to 20 ms and the suite passed 30 of 30 runs. Discarded: relaxing the test (the defect showed in the app, especially at 60 fps), requesting it for the whole process (wastes battery at idle) and rewriting the waits with high-resolution timers (more code for the same effect).
  - **Monospace font:** `monospace` is a fontconfig alias; `Cascadia Mono` and `Consolas` are added as alternatives.
- **Accepted Windows differences:**
  - A file a decoder has open cannot be moved or deleted until the project tab is closed.
  - The preview decodes in software (VAAPI is Linux only; D3D11VA is not implemented).
  - `tools/measure.sh`, `tools/run-isolated.sh` and the GPU mode of `Lienzo.Bench` are Linux only.
- **Audio reference in the tests:** a new `ffmpeg` trims the AAC tail padding and the bundled libraries (8.1) and Mint's `ffmpeg` 6.1 do not. The test compares the common part and allows less than one packet (1024 samples) of difference at the end.
- **Discarded:** skipping the audio tests on Windows (they would not test OpenAL loading or output); setting `ALSOFT_DRIVERS` only in `build.ps1` (a direct `dotnet test` would play through the speakers); installing OpenAL Soft on the system (one more manual step and no pinned version).

## D-029 — English as the default language and as the project's language

- **Date:** 2026-12-21 (at Mini's request; replaces the language part of D-013)
- **Decision:**
  - Everything written into the project is in English (code, comments, logs, tests, scripts, documentation, commits). Chat replies to Mini stay in Spanish.
  - The UI starts in English; Spanish is the second language. `Resources/Strings.resx` is English (neutral, `NeutralLanguage=en`) and `Strings.es.resx` is the Spanish satellite; `AppSettings.Language` defaults to `en`, also for unsupported values.
  - `Localizer.SetLanguage` applies the culture to the thread even when the language does not change, so that starting in the default language formats numbers and dates the same way as switching to it.
- **Existing settings:** a `settings.json` that already stores `"language": "es"` (written by any earlier run) keeps Spanish. It is not migrated: a stored value cannot be told apart from a deliberate choice.
- **Discarded:** keeping Spanish as the neutral resource and only changing the default (a missing key would fall back to Spanish in an English-first app); migrating stored settings (would override a user's choice).
- **Not rewritten:** git history keeps its earlier content.

## D-030 — Voice-over recording: capture, alignment and file safety

- **Date:** 2026-12-21 (phase 5f)
- **Capture:** OpenAL capture through minimal interop on the same library as D-028 (`OpenAlLibrary`), behind `IAudioInput`. 48 kHz mono 16-bit, one second of ring buffer, read every 10 ms by the `VoiceRecorder` thread. `ALC_EXT_disconnect` detects an unplugged device where the driver reports it. Silk.NET has a capture extension, but the device list already needed direct interop.
- **Alignment with the video:** the capture starts before playback. When the master clock first reports a position beyond the starting one, the sample of the starting position is computed as `captured − (position − start)`, plus the latency compensation; earlier samples are discarded (they are kept in a two second ring until then) and missing ones are silence. If the clock never advances, the audio is aligned with the request after two seconds. A positive compensation moves the recording earlier.
- **File safety:** audio is written to `<name>.wav.part`, created with `FileMode.CreateNew`. The RIFF sizes are updated after every block and only once the block is on disk, so the part file is a playable WAV even after a crash. On stop it is renamed with `overwrite: false` to `<name> NNN.wav`, a number that was free. A full disk or a lost device ends the recording and keeps what was captured. Only an empty recording (no frames) is deleted.
- **Length:** the file is padded with silence to a whole project frame, so the clip and the file have the same length.
- **Tests:** they use a fake `IAudioInput`. No test opens a real capture device: the null backend of `tests/alsoft.ini` does not cover capture, which still goes to WASAPI.
- **Not covered:** a crash leaves the `.wav.part` next to the project; it is not imported automatically (renaming it to `.wav` is enough).

## D-031 — Voice-over recording in the editor

- **Date:** 2026-12-21 (phase 5g)
- **One click (changed the same day, requested by Mini):** Record needs no setup and opens no dialog. With no track armed it arms the voice track, creating it (one undo step) only if the project has none. The project remembers that track; arming another by hand ("R") makes it the voice track. Arming opens the microphone and disarming releases it; it is not saved and is not an undo step.
- **Unsaved projects:** the take is written to the app's recordings folder (`AppPaths.RecordingsDirectory`, one subfolder per document). Saving copies the takes next to the project, including those only reachable through undo, points the references at the copies and removes the originals once the project file is written; a failed save leaves everything as it was. Nothing else deletes them: closing without saving keeps the files.
- **Referenced, not embedded:** the take is an ordinary external media reference.
- **Placement:** the take goes to the voice track and replaces only the stretch it overlaps (clips there are cut, split or removed, and a cut clip is unlinked from its video). No audio file is changed or deleted.
- **Undo:** one step removes the take (clip and library entry) and restores what it replaced. The WAV file stays on disk.
- **While recording:** the transport only stops (Space, K, play and pause); seeking, stepping and J/L are ignored. The recording goes on past the end of the timeline. Closing the tab or the app ends the take first, then asks to save.
- **Mute other tracks:** only the armed track stays audible. With nothing left to hear, the preview follows the system clock.
- **Not added:** a keyboard shortcut for recording (no existing shortcut changes).

## D-032 — Fixes from the phase 5 review

- **Date:** 2026-12-21 (phase 5h)
- **One OpenAL context per output** was made current process-wide, so two open video projects touched each other's sources. Each operation now selects its context for the calling thread (`alcSetThreadContext`, falling back to `alcMakeContextCurrent`).
- **Unplugged output:** the playhead froze (endless underrun restarts). The clock now checks `ALC_CONNECTED` and falls back to the system clock; every start retries the device (before, one failure silenced the tab for good).
- **Cache files** (waveforms, filmstrips, thumbnails, analysis) are written to a temporary file and renamed; a failed write no longer loses the result or leaves a truncated entry.
- **Closing a video tab** cancels its thumbnail, filmstrip and waveform work.
- **Preview thread:** an I/O error reading a still or a frame now shows as a viewer problem instead of ending the process.
- **Appending a linked video** could overlap audio already on the track (a voice-over recorded first, for instance); both clips now start after it.
- **Recorder:** disposing it from its own failure handler crashed the process, and a microphone failing right after opening made the record button throw.


## D-033 — Screenshots of the UI with headless rendering

- **Date:** 2026-12-21 (visual design pass; package approved by Mini)
- **Decision:** `tools/Pixelsaurr.Shots` renders every screen, in both themes and both languages, with `Avalonia.Headless` 12.2.2 (MIT, same version as Avalonia) and real Skia drawing. It is a developer tool: not part of the solution, the tests or the published app. Audio devices are fakes.
- **Use:** `dotnet run -c Release --project tools/Pixelsaurr.Shots -- shots/after` (ffmpeg in PATH; output ignored by git). A second argument renders one variant, such as `dark-es`.
- **Limits:** no window manager, menus and pop-ups closed, software rendering. It checks layout and colours, not feel.
- **Discarded:** capturing the real window on Windows (it would drive Mini's desktop).

## D-034 — Visual design: own theme and icons on top of Fluent

- **Date:** 2026-12-21 (requested by Mini)
- **Decision:** the rules are in `docs/DESIGN.md`. Fluent stays (compact density, palette set to the same colours); theme brushes are in `Styles/Theme.axaml`, shared styles in `Styles/Controls.axaml`, and icons are path data drawn by `Controls/Icon.cs`. No new package.
- **Layout changes:** clip properties moved from under the media library to their own panel right of the viewer; panels have splitters; the start page is centred.
- **Discarded:** an icon package or icon font (another dependency and licence for about sixty glyphs); a third-party theme.

## D-035 — Video transitions

- **Date:** 2026-12-22 (requested by Mini)
- **Three kinds:** cross dissolve, through black and through white. A cut's transition is stored on the clip that starts there, centred on the cut; a free start or end takes a fade. `TransitionIn` and `TransitionOut` are optional fields of the clip in the project file, so the format version does not change and older builds simply drop them.
- **Length:** 0.5 s by default, limited only by the length of the clips (each end may take what the other leaves, or half). The requested value is what is stored; what plays is clamped, so trimming a clip and undoing it gives the transition back.
- **Dissolve without spare footage:** where a file has nothing beyond the cut, its last or first picture is held while the two mix, and the panel says so. Two whole files put one after the other have no spare footage at all, so limiting to it (what DaVinci Resolve does) would forbid the most common dissolve. Trimming the clips automatically was discarded: it would move everything after the cut and desynchronise the voice.
- **Sound:** only the sound linked to the clips follows: a dissolve overlaps the two with linear fades as far as the files have sound beyond the cut, otherwise one fades out and the next in. Detached audio is left alone.
- **Preview:** the two frames are blended on the render thread on the CPU (`FrameBlend`); a dissolve uses a second decoder when both sides are the same file.
- **Adding:** a "+" on each cut adds a dissolve; three buttons add at the edge nearest the playhead or are dragged onto one.

## D-036 — Seeing the take and setting the microphone level

- **Date:** 2026-12-22 (requested by Mini)
- **Live clip:** the timeline draws the take from the moment Record is pressed (also during the countdown) and it grows with the peaks the recorder measures, 50 per second. It is view state: the clip enters the project only when the take ends.
- **Microphone level:** a gain applied by the app to the captured samples (0–300 %, `RecordInputGainPercent`), so it behaves the same on every system and can be moved while recording. The system's own capture level is not touched; if the signal arrives already clipped, the meter says so and suggests moving away, because no gain can repair it.
- **Meter:** holds the loudest of the last 1.5 s and says silent (below −50 dB), too quiet (below −30), good, or too loud (from −1 dB or clipped input).
- **Checking without recording:** the Microphone button opens the device without creating a track.

## D-037 — Voice improvement: own effects, per track, applied while playing

- **Date:** 2026-12-22 (requested by Mini)
- **Decision:** noise reduction, three-band tone, compression and loudness are written in `Lienzo.Media/Audio/Enhancement`, with no new dependency. They belong to an audio track, are stored in the project (optional field, same format version), undone like any property, and applied by `AudioMixer`, so files are never changed and playback does not restart when they change.
- **Noise reduction:** spectral subtraction (1024-sample frames, quarter hop) against the quietest moments of each file. A file that never goes quiet gets no reduction and the panel says why.
- **Loudness:** the gain that brings the measured speech level to the target (default −16 dB, at most +30 dB), then a soft limiter. It is a speech RMS, not a broadcast LUFS measurement.
- **Analysis:** each file is read twice in the background the first time an effect needs it; until then it plays as it is. Kept in memory only.
- **Comparing:** "Hear it without changes" is view state; export must always apply the effects.
- **Discarded:** FFmpeg filters (`afftdn`, `loudnorm`, `acompressor`: a second graph beside the mixer, extra bundled libraries, and `loudnorm` needs the whole programme); RNNoise (new native dependency); writing processed copies of the files (destructive or stale).
- **Limit:** stationary noise only. Keyboard clicks, other voices or echo are not removed.

## D-038 — A calmer timeline area

- **Date:** 2026-12-22 (requested by Mini)
- **Toolbar:** record, microphone, improve voice, cut, delete and zoom. Delete and close the gap stays on it too, as an icon (used as often as delete; with its name the bar took two lines in the smallest window); the timeline is at least 250 px tall so a whole sound row fits there; separate the sound and add rows are under "More"; clip actions also in a right-click menu. Shortcuts are unchanged.
- **Transitions** stay on the toolbar. A first version moved them to a tab of the left column; that added a click, and Mini asked for them back (2026-12-22).
- **Narrow window** (editor below 1150 px): microphone, improve voice, the three transitions and "More" show only their icons, with the same tooltips, so the bar stays on one line.
- **Row headers:** silence, listen alone, record here and volume, always on view (the header is 256 px wide); only "improve the sound" is in the "⋯" menu. A first version hid listen alone and record in that menu; Mini asked for them back (2026-12-22).
- **Removed:** the decoder figures under the viewer (`Pixelsaurr.Bench --playback` still measures them).

## D-039 — Timeline zoom and horizontal scroll bar

- **Date:** 2026-12-22 (requested by Mini)
- **Zoom:** + and − double and halve the scale and centre the playhead; Ctrl + wheel changes it by 1.5 per notch and keeps what is under the mouse. Limits are relative to the content: out to half the size of the whole project, in to 48 px per frame. The old fixed floor of 2 px/s kept long projects from fitting.
- **Ruler:** from 24 px per frame it marks every frame and labels mm:ss:ff.
- **Scroll bar:** own control under the tracks, shown when there is more than fits: the handle is the part on screen, a red mark is the playhead, pressing outside the handle jumps there. The stock scroll bar pages on a click instead of jumping.
- **Following:** during playback and recording the view turns a page when the playhead leaves it, except while the bar is held.
- **Effect names** carry the usual term next to the plain one, e.g. "Good volume (normalize)".

## D-040 — The waveform shows what will be heard

- **Date:** 2026-12-22 (requested by Mini)
- **Drawing:** clip and row volume and fades are applied while drawing, with the mixer's own fade function. Effects are rendered through the playback chain (`ProcessedAudioDecoder`) into a copy of the file's peaks, on one low priority thread per row and file, the part on screen first. Originals are never written. Discarded: estimating each effect's result from the settings, which would not match the sound.
- **While dragging** a newer value abandons the off-screen part only, so what is visible keeps updating.
- **Scale:** heights follow the square root of the level so the noise between words is visible.
- **Red:** past full scale, or recorded at full scale; the message under the toolbar says which and what to do. The effects end in a limiter, so effects alone rarely turn anything red.
- **Compare:** "Hear it without changes" draws the original, with the improved sound as a yellow outline. A silenced row is a flat line over a faint ghost.
- **Noise reduction at 0** now skips the transforms (same output, faster drawing).

## D-041 — Export: the app makes the pictures and the sound, ffmpeg only compresses

- **Date:** 2026-12-22 (phase 6). Replaces the `filter_complex` part of D-002 and of the stack in `CLAUDE.md`. The rest of D-002 stands: the `ffmpeg` executable, as a separate process, with progress read from `-progress pipe:1`.
- **Decision:** `VideoExporter` takes an immutable copy of the timeline and makes every frame with `FrameComposer` (the class the viewer uses) and every sample with `AudioMixer`. The sound is written first to a temporary file; the pictures then go to `ffmpeg` through its standard input, already converted to YUV 4:2:0 BT.709.
- **Why:** the export has to look and sound like the preview. With `filter_complex` there would be two implementations of transitions, held frames, fades, mute, solo and "Improve voice", and the last one has no `ffmpeg` equivalent at all (D-037). It also avoids command lines with hundreds of inputs and differences between ffmpeg 6.1 (Mint) and 8.
- **Cost:** decoding and composing use the processor; the graphics card only compresses. Measured in `docs/PROGRESS.md`.
- **Exact copy:** always the original files at the export size, never the reduced preview; effects always on, even while "Hear it without changes" is pressed; it waits until the files of improved rows are measured.
- **Discarded:** `filter_complex` (above); encoding with the bundled LGPL libraries (no libx264, and a failure of an encoder would take the app with it); one intermediate file per clip (disk space and double compression).

## D-042 — Encoders, quality and fallback

- **Date:** 2026-12-22 (phase 6)
- **H.264, in order:** AMF on Windows or VAAPI on Linux (each `/dev/dri/renderD*`), then libx264, libopenh264 and `h264_mf`. Each candidate compresses a few test pictures first, because being listed in `ffmpeg -encoders` does not mean that the computer can run it. If one fails halfway, the picture starts again with the next, without asking.
- **WebM:** VP9 in software in its realtime mode. Its default mode ran at 0.2 times real time on the development PC, against 2.9 now, so it would be unusable on the reference laptop. Hardware VP9 was left out: few cards have it.
- **Quality:** constant quality in three steps (best, good, small file) instead of a bit rate, so simple and busy videos look alike; a fixed bit rate is an advanced option.
- **Discarded:** NVENC and QSV (no hardware here to try them on; VAAPI already covers Intel on Linux), H.265 and AV1 (they do not play everywhere, which is what the presets promise).

## D-043 — Exporting for someone who never did it

- **Date:** 2026-12-22 (phase 6)
- **Dialog:** four cards that say what each one is for (Full HD to share, HD to send, WebM for a web page, only the sound) with one marked. Size, pictures per second, quality, bit rates and the graphics card are under "Advanced options", closed by default. The suggested card does not enlarge a small project.
- **While it runs:** a bar above the timeline with percentage, time left and Cancel. The project can go on being edited; the file is what the timeline was when the export started. Recording waits: a busy computer could spoil a take. Closing the tab or the app asks first.
- **No half-made files:** the file is written hidden next to the destination (`.name.xxxxxxxx.part`) and renamed at the end, so an older file with that name survives a cancel or a failure. A note in the state folder (`exports/`) lets the next start delete what a crash left.
- **Saving meanwhile:** the first save moves the takes next to the project; the old copies are deleted only when the export has finished with them.

## D-044 — A package that works on a computer with nothing installed

- **Date:** 2026-12-22 (phase 7, requested by Mini). Changes the export part of D-002 and the OpenAL part of D-028.
- **ffmpeg for exporting:** the executable of the same pinned LGPL "shared" build as the preview libraries ships in the `ffmpeg` folder; it only adds `avfilter` and `avdevice` (~40 MB). Order: the path in Settings, any `ffmpeg` in `PATH`, the bundled one; the first that runs is used, so a wrong path no longer stops an export.
- **Why an installed one goes first:** it is usually a GPL build with libx264, and on Mint it can use VAAPI, which the bundled build cannot (D-020). The bundled one makes H.264 with the graphics card (AMF) or OpenH264, by bit rate instead of constant quality (D-042).
- **Discarded:** shipping a GPL build (it would impose its license on the package), downloading ffmpeg on first use (needs a connection and one more thing to explain).
- **OpenAL on Linux:** the system's comes first. The package carries another in `openal/libopenal.so.1`, only loaded when there is none. Silk.NET looks for the same name and gets the one already loaded.
- **Visual C++ runtime on Windows:** `soft_oal.dll` needs `msvcp140.dll` and `vcruntime140*.dll`, which a clean Windows does not have: the app opened, but without sound or microphone, and no development PC would show it. `build.ps1 package` copies them from the Redist folder of Visual Studio, which its license allows. All other native files were checked: they need nothing outside the package and Windows itself.
- **`lienzo --check`** uses everything that travels in the package (image codecs, FFmpeg, the four export formats with the bundled ffmpeg, OpenAL) without opening a window, and returns 1 if something fails. The Linux installer runs it.
- **Licenses:** `packaging/licenses` has the list and the full texts; publishing adds the notices that each NuGet package and the .NET runtime bring. A test fails when a package that ships is not in the list. Corrections to D-004: FFmpeg.AutoGen 8.1 is MIT, and Svg.Custom is MS-PL (it can be shipped as a library with its text). LGPL files are separate and replaceable, with links to their source.
- **Shape of the packages:** Windows, a zip with a folder. Linux, a `tar.gz` with an installer for the current user (menu entry, icon, no administrator rights), and an AppImage when `appimagetool` is there. The Linux `tar.gz` can also be made on Windows. No Windows installer: it would need another tool and, unsigned, would warn the same.
- **Pending for Mini:** Lienzo itself has no license file; choose one before publishing it. H.264 patents matter if it is ever sold.

## D-045 — Large illustrations: the still part is kept painted

- **Date:** 2026-12-22 (phase 7, requested by Mini)
- **Decision:** `SceneCache` paints what does not change into a picture a quarter larger than the screen on each side, in graphics memory when there is any. Dragging and panning copy it and paint only the selection.
- **When:** from 400 drawing operations, and from the second frame of the same drawing and zoom: while editing or zooming every frame is different and the copy would be wasted. It only moves by whole pixels, so nothing looks blurred.
- **Memory:** about 9 MB at 1366 × 768, only with large drawings. Graphics memory is freed on the render thread; the copy of a closed tab waits for the next frame of any illustration.
- **Measured** with `Pixelsaurr.Bench --vector` (now also on Windows, through the ANGLE library Avalonia uses): `docs/PROGRESS.md`.

## D-046 — Images and illustrations for someone who never edited a picture

- **Date:** 2026-12-22 (requested by Mini)
- **One bar for both:** add picture, undo, redo, cut, copy and paste on the left, Export in the accent colour on the right. Images add light and colour, crop, resize and rotate, which until now were only in menus.
- **Messages go where the help is.** Refusals ("the layer is locked") were in small grey text in a corner of the status bar. They now take the place of the hint until the next change.
- **Dropping a picture on an open image or illustration adds it** as a layer or object; dropping it on the tabs or the menu opens it. Before, it always opened another tab, and there was no way to put two photos together.
- **Saving says what it was for:** a `.lienzo` file is for going on editing; "Export" makes the file to share.
- **PNG is the first choice** when exporting an illustration: a person who does not know the formats can open and send it. Each format says what it is for.
- **Copy uses the system clipboard** as a picture, so it works with other programs; inside Lienzo, illustration objects stay editable.
- A layer moved partly out of the image kept those pixels only while the project was open. Since D-049 the `.lienzo` stores them too.

## D-047 — The window and the panels open as they were left

- **Date:** 2026-12-22 (requested by Mini)
- **What is kept:** size, position and whether it was maximized (`WindowPlacement`), and the size of each panel of the three editors (`PanelSizes`), in `settings.json`. They are written when the app closes. A maximized window also keeps the size it goes back to.
- **When it does not fit** (monitor gone, other resolution or scale): it moves to where all of it can be seen, and only shrinks if it has to. If its monitor is gone, it opens in the middle of the main one.
- **Panels in a small window** shrink without forgetting their size. Tabs of the same kind share it.
- **Tests with the real window:** `tests/Pixelsaurr.Ui.Tests` lays out and clicks the real views in memory with Avalonia.Headless, already used by `Lienzo.Shots`. They have their own project because a process can only have one UI thread.

## D-048 — One kind of slider for the whole app

- **Date:** 2026-12-22 (requested by Mini: the volume of a row jumped from 99 to 101 and could not go back to 100)
- **Cause:** the bar of a row is about 90 pixels long and has 200 values, so one pixel is more than two of them.
- **`ValueSlider`** replaces every `Slider`: whole steps, a magnet of 3 pixels at the normal value, double click to go back to it, and arrow keys (one step), PgUp/PgDn (ten), Home and End. The handle does not jump when it is taken by its edge.
- **`ValueText`** is the number next to it: a click turns it into a field. In dialogs there already was a number box.
- **Undo:** each drag, double click, key press (also held down) or typed number is one step. The history merged two adjustments of the same slider if nothing was done in between; now `UndoHistory.EndMerge` separates them. An adjustment that ends where it started leaves no step.
- **Normal values:** 100 % for volumes and opacity, 0 dB for the tone, and the starting value for the rest.
- **Not changed:** the colour picker, which belongs to Avalonia, and the scroll bars. Settings has no sliders, only number boxes.

## D-049 — Layers keep what is outside the canvas

- **Date:** 2026-12-22 (requested by Mini: a layer moved partly out lost that part when the project was closed)
- **`RasterLayer.Pixels` is still the size of the canvas**, so painting, selecting, exporting and undo did not change. What is beyond it goes in `RasterLayer.Outside`: up to four pieces, one per side, cut to what is painted. A 24 MP photo moved a few pixels costs a thin strip and not another photo.
- **File:** one more PNG per piece and an optional `outside` field in the layer. The format version does not change: older projects open the same, and an older version of the app opens a new project showing what is inside the canvas (it loses the outside if it saves it).
- **What follows the layer:** moving it or part of it, rotating, flipping, resizing the image or the layer, merging down, duplicating, undo, and adjustments without a selection. A larger canvas shows it.
- **What drops it:** cropping, flattening, and the sides that "Canvas size" trims. Copy and the tools only see what is inside the canvas.
- **Discarded:** layers of any size with their own position. Cleaner on paper, but every tool, tile and undo step assumes the size of the canvas.

## D-050 — Lienzo is now called Pixelsaurr

- **Date:** 2026-12-22 (requested by Mini)
- **What changes:** the name of the app, executable, solution, projects, namespaces, scripts, packages, installer and texts. The decisions above and the earlier commits keep the old name: they say what was true then. The folder and the repository are renamed by Mini, and nothing reads their name.
- **Projects:** new ones are `.pixelsaurr`, with `"format": "pixelsaurr"`. The structure and its version number are the same. A `.lienzo` opens forever and *Save* stays in that file, still marked `"lienzo"`, so an old copy of the app can open it too. *Save as* always makes a `.pixelsaurr`; if the name has to be corrected and is taken, the dialog opens again instead of replacing the file.
- **Data (`LienzoData`):** the first start copies settings, recent files, autosaves and recordings, and only reads the old folders. Settings go before the window; the rest in the background, with a notice that can be cancelled.
    - Each file is written under another name, flushed and renamed; an autosave session goes whole. `copied-from-lienzo.txt` notes each step, and `done` is the last line. The next start skips what is noted, so it neither repeats a copy nor brings back something discarded in between.
    - Settings changed after a failed attempt win over the old ones, and both lists of recent files are joined.
    - Projects are not rewritten: a path to the old recordings is resolved to its copy when the project is opened.
    - The cache is not copied because it makes itself again. Neither are the logs, nor the notes of exports cut short.
- **Linux package:** installs beside an existing Lienzo and says how to remove it.
- **Icon:** pixel art on a grid of 16 × 16, so 16 px is the drawing itself and not a reduction. Of three, the head of a rex fills the square best and keeps its face at 16 px. The others stay in `packaging/icons`; `make-icons.py <name>` puts another one in place (it needs Python with Pillow; building the app does not).
- **Discarded:** moving the folders (an old copy of the app would find nothing, and a failure halfway would be worse) and converting `.lienzo` files when they are opened.

## D-051 — Choosing by color, and removing a background without an AI model

- **Date:** 2026-12-22 (requested by Mini, like D-052 to D-056)
- **Magic wand:** compares each channel with the color clicked. All selections share four modes (new, add, subtract, intersect) and a soft edge.
- **Remove the background:** guesses the colors of the background from the edge of the photo, marks what is connected to them (see also D-057), and lets the person add (click) or take out (Alt+click) before anything changes. A sky that goes from one color to another counts as one background: the shades next to those found are added, up to eight. It works with skies, walls and plain tables. With hair, or a background full of things, it has to be corrected by hand.
- **Nothing is erased:** "Remove this", "Keep only this" and the background go to what the layer hides (D-053). Del still erases.
- **Local AI model:** added later (D-058). At the time: BiRefNet lite would be the choice (MIT, 114 MB with 16-bit numbers or 224 MB). U²-Net small (Apache-2.0, 4.6 MB) is lighter and rougher. RMBG-2.0 does not allow commercial use. All of them need ONNX Runtime (MIT). None was run, so quality, time and memory on the reference laptop are not known.

## D-052 — Removing a spot by copying a similar piece

- **How:** looks around the painted area for the piece whose surroundings look most like it, and fits it with the light and color of the edges. It compares up to 400 points of the surroundings, so its cost depends on the spot and not on the photo. Long strokes are done in pieces, each from the place that suits it best.
- **Limit:** it repeats what is near. For something large in front of a detailed background, "Copy one part over another" gives more control.
- **Discarded:** building the hole from hundreds of tiny patches, much slower, and an AI model.

## D-053 — Layer masks are "Hide without erasing"

- **`LayerMask`:** one byte per pixel (24 MB for a 24 MP photo), made only when something is hidden. The word *mask* does not appear in the app: there is a brush that hides or brings back, "See what is hidden", "Bring it all back" and "Erase what is hidden".
- It follows the layer when it is moved, rotated, cropped, resized, duplicated and undone. Merging two layers applies each mask first.
- **File:** optional fields in the manifest, without a new version. An older version of the app opens the project without the masks or effects: what was hidden is seen again.

## D-054 — Shadow and outline are kept as settings

- **`LayerEffects`** are computed when drawing, in blocks of 512 pixels, and can be changed or removed at any time. They follow what the layer shows, also after hiding a part.
- A layer that fills the image has no room around it: the window says so instead of seeming broken.

## D-055 — One slider to improve a photo

- **Improve** measures light, contrast and color cast once and corrects them gently; the slider says how much. Extreme photos (a night, a sunset) are limited on purpose, so that they do not turn gray.
- **Color temperature** and **Dark and bright areas** are apart. The second one lights a dark face without a halo around it (guided filter).
- **Straighten:** draw a line over what should be level or upright, or use the slider. The result is the largest straight frame with the same proportions.

## D-056 — The image editor asks what you want to do

- **Ten goals** at the top of the right panel, in the words of the person ("Remove a spot") and not of the tool ("Healing brush"). They open the same tools and windows as always. The list folds, and folds by itself in a low window.
- **Before:** a button in the first row that shows the image as it was opened while it is held. Windows with sliders have their own, for that change only.
- **`BeforePicture`** keeps one compressed copy, and opens it only while it is looked at: an uncompressed one would take 96 MB for as long as a 24 MP photo is open. With JPEG quality 92 the difference cannot be seen. An image that started empty has no before.
- *(Replaced by D-062.)* **Tools that change a picture leave an empty layer:** after adding a layer, "Remove a spot" did nothing on it. The goal now goes to the first layer below with something in it.
- **Two columns of tools** when the window is too low for one: fifteen tools do not fit in a 768-pixel screen, and the last ones could only be reached by scrolling.

## D-057 — The mark of the background is adjusted live

- **Date:** 2026-12-22 (requested by Mini, after a photo of fruit on a table: tolerance 32 ate the pear and 16 left part of the table)
- **`BackgroundMap`** says, for each pixel, the lowest tolerance that takes it as background. It is made once (about 0.3 s with 24 MP); after that, a tolerance is only a comparison. The way in from the edges also counts the contrast it crosses, so a pear of the color of the table is kept by its outline. Above 2.5 MP the way is looked for in a smaller copy, and the edges are decided at full size.
- **First tolerance (`ToleranceGuess`):** the one whose outline goes along the clearest edges, without getting much longer (it went into something) or losing outlines it had (it swallowed something). With the photo of the fruit it gives 24, and the fruit is whole. Among the wallpapers of Windows it went from 7 to 60. With a landscape or a plain picture it can only guess. Double click on the bar goes back to it.
- **Clicks** are kept as the least and the most that each pixel can be marked, over any tolerance, whatever their number. Each keeps the tolerance it was made with, and does not cross outlines either.
- **Large photos:** while the bar moves, a mark of up to 1.5 MP is drawn (about 30 ms); 0.12 s after it stops, the exact one is made. "Remove what is marked" waits for it.
- **One undo step** for the mark, its settings and its clicks: a click is taken back with the opposite one (Alt). Undoing the removal goes back to the mark, which can still be adjusted. Choosing another tool pauses it; any other change of the selection ends it.
- **Red tint** over what will be removed, besides the dashed line. The tolerance of the bucket and the wand is a separate value, and also has a bar now.

## D-058 — BiRefNet lite finds the subject of a photo, on the computer

- **Date:** 2026-12-22 (requested by Mini, who allowed the model and ONNX Runtime). Replaces what D-051 left open.
- **Compared before adding it**, with nine photos of free licence and one of fruit: loose hair, curly hair, a dog, a cat, groups, a market. By color fails completely with hair, animals and groups; the model gets all of them. By color takes 0.07–1 s and 30–230 MB, and the model 6–9 s and 1.4–1.6 GB while it works.
- **The small file** (16-bit numbers, 114 MB) and not the full one (224 MB): over the ten photos, the marks differ by 0.024 out of 255 on average.
- **The file is changed before shipping it** (`tools/Pixelsaurr.Model`). As published, its 20 deformable convolutions are spelled out in 2,240 extra steps and take 13–15 s and 6 GB. ONNX 22 has that operation and ONNX Runtime 1.32 does it on the processor: half the time, a quarter of the memory, the same marks, and a file of 92 MB. The weights are not touched.
- **Not in git** (GitHub refuses files over 100 MB, and it would weigh forever): `tools/fetch-model.*` downloads a fixed revision and checks the SHA-256 of what comes and of the result. `package` needs it. The app never downloads anything and no photo leaves the computer; the telemetry of ONNX Runtime is switched off.
- **Memory:** the model is loaded for each photo and let go at the end (3–4 s of the total, for giving back 1.5 GB). Before starting it looks at the free memory of the system: with less than 2 GB, or if the model or the library is missing or fails, the background is marked by its color and a message says why.
- **Progress and cancelling:** ONNX Runtime does not tell how far it is, so the bar follows the time of the last run and slows down at the end. Cancelling is immediate: the run is stopped, and a loading that is under way ends by itself in the background.
- **Only the processor.** DirectML comes in another package, stopped at 1.24, and does not have the deformable convolution; on Linux it would need CUDA. Neither is simple or safe.
- **In the app:** the mark is the one of D-057 (red tint, clicks, soft edge, trim, one undo step), and *Find it* changes between "By itself" and "By its color" keeping what was corrected. There is also a brush. The answer of the model is made larger without sharpening: matching it with the large photo (guided filter) was tried and damaged the hair in front of leaves.
- **The same separation** blurs the background, takes its color away, brightens the subject or moves it to a layer. It is kept, corrected or not, until the pixels of the layer change, so the model runs once. The blur only counts what is background, so the subject leaves no halo. The new layer keeps all the pixels and hides the background, and the old one hides the subject.

## D-059 — Folders of layers

- **Date:** 2026-12-22 (this and the next three, requested by Mini: with a locked photo and a drawing over it, it was impossible to work on one of them)
- **`LayerTree`:** the arrangement is a tree that never changes; another arrangement is another tree, so undoing it is going back to the previous one. Pixels are not copied.
- **A folder is drawn apart and then placed** with its opacity, its blend mode and what it hides. A folder with nothing of that is drawn as if it were not there, and takes no time or memory.
- **Locking counts for everything inside**, and a folder with something locked inside is not moved or changed.
- **PSD:** Magick.NET gives the layers and not their folders. `PsdFolders` reads only the records of the layers, with Adobe's published format, and the pixels still come from Magick.NET. If anything does not match, the layers open without folders, as before.
- **File:** optional fields. Older projects open the same.

## D-060 — While something is dragged, the whole picture shows one value

- **The formula of the opacity was right.** At rest, 0, 25, 50, 75 and 100 % gave exactly what had to be on the screen. While dragging, the tiles of the canvas arrived one by one: with 24 MP, 101 of 101 frames mixed old and new values in blocks, up to 200 levels (of 255) away. That was the jump.
- **`LiveView`** makes one picture of what is on the screen, at the size of the screen, for each value, and shows it only when it is whole. Now 0 of 101 frames mix values. When nothing changes for a moment, the tiles are made and take its place.
- With 20 layers of 24 MP: about 0.4 s for the first picture (it reduces each layer once) and then 4.5 ms (14 ms with masks, shadow and a folder).
- `docs/images/opacity.png` has the five levels, calculated and as they are seen: they differ by 1 level at most.

## D-061 — A layer keeps its original while it is scaled and turned

- **`LayerSource`:** the pixels as they were before the first change of size or angle, and where they go now. Each change starts from them, so making a layer small and large again gives exactly the same pixels. Painting on the layer makes a new original from what is seen.
- **It takes memory:** the painted part of the layer once more, only for layers that were scaled or turned. It is shared with the undo steps and saved in the project (optional fields).
- **Adjustments** change the original too. What is hidden also has its own.
- Discarded: keeping only a matrix and drawing the layer from it every time. Brushes, selections and fills would all need to work on turned pixels.

## D-062 — Everything says what it acts on

- **A selector, "This layer / Whole image"**, at the top of the right panel, next to the name and the thumbnail of what is being edited, and again in the options of Crop and Straighten. It starts on the layer. With a single layer it is not shown: both are the same, and it works on the image as before.
- **Cropping a layer hides** the rest (D-053), also what is outside the canvas, and "Bring it all back" recovers it. Cropping the whole image does cut the canvas.
- **Locked layers do not change.** With "Whole image" a window says which ones would, before doing it. Merging everything asks as well.
- **The chosen layer never changes by itself:** adding a picture used to choose it, and tools used to jump from an empty layer to another (D-056). Now the picture is added and shown, and an empty layer is said to be empty.
- **One tool to choose, move, scale and turn** (V) instead of a transform mode to enter and leave. Proportions are kept unless Shift is held, sizes and places are whole pixels when the layer is straight, and each drag is one undo step. With a pixel selection it moves those pixels, as before.
- **Clicking** chooses the topmost layer with something painted there, also a locked one, to see which it is. Dragging never takes a locked one.

## D-063 — Releases are made by GitHub Actions

- **Date:** 2026-12-23 (requested by Mini)
- **One workflow** (`.github/workflows/ci.yml`): every push to `testing` and `master` builds and tests on Windows Server 2025 and Ubuntu 24.04. A tag `v*` then makes the packages, tries each one after extracting and installing it, and leaves a **draft** release with their SHA-256. Publishing is always done by a person.
- **Minutes and storage:** a newer push cancels the run before it; a commit that passed in `testing` is not tested again in `master`; .NET and Inno Setup are the ones the machines already have. There are no artifacts: the packages go straight to the draft, because the three together (about 600 MB) are more than the free storage. FFmpeg and the model are kept in the cache.
- **Permissions:** reading the code, except the jobs that write the release. Actions are fixed by commit, and the only ones used are GitHub's own.
- **The tests are the same everywhere, and none is skipped.** On Ubuntu there is a PulseAudio with an output and a microphone that are not real. The machines with Windows have no microphone: there the test checks that the list agrees with what Windows says.
- **Found by the first run on Linux:** the sound of a WebM made with the `ffmpeg` 6.1 of Ubuntu and Mint was a few milliseconds late. That version moves the sound to zero when it copies it, and Opus starts before zero. `-copyts` keeps the times, and changes nothing with later versions.
- **Found by its slower machines, and true everywhere:** the tooltip of a slider opened over the picture in the middle of a drag, and the tiles could be seen changing in batches when the first live picture (D-060) took more than 150 ms. The tooltip now waits for the end of the drag, and the tiles for the live picture.
- **Found by the first package made on Linux:** no license notices were found, because they are looked for by name and Linux tells `LICENSE` from `license`. The build stopped by itself, as it should, and now looks for them in any case.
- **Found by running the same tests many times:** closing an image with a redraw on its way could close the program, because it asked for tiles that were already freed. What is left in the queue of a closed image now does nothing.

## D-064 — Installers that only remove what they brought

- **Windows: Inno Setup**, for the current user, in `%LOCALAPPDATA%\Programs\Pixelsaurr`. It never asks for an administrator. MSIX was discarded because it has to be signed, and WiX because it is harder for the same result.
- **`files.txt`** goes with the program and names every file of the package. Updating removes the ones the new version does not have, and removing takes only those. A project saved in the folder of the program stays. Before, `install.sh` deleted the whole folder.
- **Linux copies the new version first** and changes it only when it is all there, so a full disk leaves the old one working. It leaves `uninstall.sh` in the folder of the program.
- **Not while it is open:** the installers ask to close Pixelsaurr instead of closing it, because there may be something to save. On Windows the program holds a named mutex for that.
- **File types** `.pixelsaurr` and `.lienzo`: optional on Windows, and taken away only if they still belong to Pixelsaurr.
- **Tested by a machine at each release** (`test-installer.ps1` and `test-installer.sh`): install, update over an older version, remove, and look for what the user had.
- **Not signed:** a certificate is paid every year. The README explains the warning.

## D-065 — ONNX Runtime does not report anything, on Linux either

- **Date:** 2026-12-23
- **What happened:** since D-058 the app turned the telemetry off with the function ONNX Runtime has for it. Its `Privacy.md` says that this comes too late on Linux: when it is loaded, it already makes a number that identifies the computer and may send that it was started. Never the photo. It was seen in the log of the first package tried in Actions. The library for Windows has no such sender: it only writes events for Windows itself, which the function turns off.
- **Now** `ORT_DISABLE_TELEMETRY=1` is set when the program starts, with `setenv` of the system, because the variables that .NET changes on Linux are a copy that libraries do not see. If it cannot be set, the model is not used and the background is marked by its color.
- **Checked:** a test looks for the sender in the library of each system, so that an update of the package cannot bring it to Windows unnoticed, and the release fails if the package mentions telemetry when it is tried.
- **Discarded:** building ONNX Runtime without it (hours for each version), and staying in an older version (without the deformable convolution that D-058 needs).

## D-066 — Titles are clips without a file, drawn over the picture

- **Date:** 2026-12-31
- **What a title is:** a clip on a video track with its words and look (`TitleSettings`), pointing to a media entry of kind `Title` that has no file and is not shown in the library. So it is moved, trimmed, cut, deleted and undone by the code that does that for every clip.
- **Where it is drawn:** `FrameComposer.FrameAt`, which the viewer and the export both use, draws the titles of that moment over the finished picture, whatever row they are on. Sizes are pixels of the project frame and the position a fraction of it, so a smaller preview and a larger export look the same. Nothing is drawn outside the project frame.
- **A row above:** "Add title" never uses the first video row, because videos added from the library go after what is on it.
- **No transitions on titles:** they have their own fade in and out, on the clip.
- **Format 4 only when needed:** earlier versions do not know the kind `Title` and would say the file is damaged. A project with a title is written as format 4, which they reject as newer; any other is still written as 3.
- **Fonts** are those of the computer. A project opened where its font is missing uses another one, and keeps the name.
- **Discarded:** `ffmpeg`'s `drawtext` (the viewer would not match the file, D-041), rendering each title to an image file (a file to keep and to lose), and a separate title track kind (a second set of editing rules).

## D-067 — Subtitles are written on the computer with whisper.cpp, as titles on a row of their own

- **Engine:** Whisper.net 1.9.6 (MIT), which wraps whisper.cpp and ggml (MIT) and brings them built for Windows and Linux.
  Only the libraries of the system the app is made for are copied. It adds Microsoft.Extensions.AI.Abstractions (MIT).
- **Models:** not shipped. `ggml-base.bin` (148 MB) by default, `ggml-small-q5_1.bin` (190 MB) as the better one, from a fixed
  revision of huggingface.co/ggerganov/whisper.cpp (MIT), after asking and stating the size, checked against their SHA-256
  and kept in the per-user data folder (not in the cache, so clearing it does not download them again).
- **Format:** each line is an ordinary title clip on a video track marked as the subtitles one. Preview and export draw them
  with the same code, the title controls edit them, and summaries and cuts move them with the rest.
- **Invented text:** Whisper writes words over silence. A line is kept only where the voice is measured, and its times are
  trimmed to it.
- **Measured** (Ryzen 5 3600, 4 threads, synthetic voice): 74 s of speech in 5.4 s with the base model and 17.6 s with the
  small one, about 0.5-0.6 GB of memory for the whole test process. **Not measured on the reference laptop**; an i5-8250U is
  expected to take two to three times as long.
- **Discarded:** cloud services (paid and send the voice away); Vosk (weaker punctuation and no timing as good); running a
  `whisper` executable (nothing gained over the library).

## D-068 — Pauses are found by the loudness of the voice row, and cut the same way for "Cut silences" and "Summary"

- The loudness is the RMS of the speech band (roughly 100-4000 Hz) every 10 ms, of the chosen voice row only, so music on
  another row does not cover the pauses. The threshold follows the sensitivity between the floor and the level of the voice,
  and 0.15 s are kept around the speech.
- A cut chops video, its linked sound and the voice. Titles, stills and unlinked sound (music) are not chopped: their start
  and end move with the picture.
- The summary is a copy of the project with those cuts, a 0.2 s dissolve at the video joins and 0.08 s fades elsewhere,
  saved as "name - summary.pixelsaurr" (or "resumen"), numbered if it exists.
- Discarded: a neural voice detector (another model and library for what loudness does well enough on a narration).

## D-069 — Lowering music, speed, color, stills and markers

- **Ducking** is a property of a music row. The times when there is a voice come from the same loudness measurement, and the
  gain is a pure function of time, so preview and export are identical.
- **Speed** stretches the sound with WSOLA (written here, about a hundred lines) that starts again every 50 pieces, so that
  seeking gives the same samples as playing through. Discarded: ffmpeg's `atempo` (the preview does not go through ffmpeg)
  and SoundTouch (another native library).
- **Color** is a lookup table applied to the decoded frame, in the one path preview and export share.
- **A still** is a clip with `Frozen`: it shows one moment of its file for as long as it lasts.
- **Format 5** is written only when a project uses one of these, markers or subtitles; otherwise 4 or 3 as before, so that
  earlier versions still open what they can.

## D-070 — Brushes are kinds of the same stroke

- Each brush is how one dab covers pixels; color, opacity, selection, undo and the eraser stay in `PaintStroke`. Smudge is a
  stroke of its own, since it moves paint. Grain and spray use a fixed seed: the same gesture gives the same picture.
- The samples in the list are painted by the engine itself, so they cannot differ from it.
- Tablet pressure comes from Avalonia's pen pointer; a mouse paints at full pressure, and ink then thins with speed.

## D-071 — Video tools in the left column; open tabs announced; the summary does not ask

- The toolbar between the viewer and the timeline took height, which is what a 16:9 screen lacks, while width was spare.
  Its buttons are now in the left column, under the library, in five groups (voice and sound, cut and edit, transitions,
  automatic, markers and rows), with icon and name. What was under "More" has its own button. The column is as tall as the
  editor, so the timeline starts to its right; when the tools do not fit (1366×768) they scroll, with Export fixed below.
  Discarded: a column only as tall as the viewer (the tools would get about 200 px at 768), icons without names, and menus.
- The recording and "Cut silences" panels open under their buttons; the export message is drawn over the picture; the next
  step is beside the playback controls (whole in its tooltip); timeline zoom is in the corner above the row headers.
  Nothing but the playback controls is between viewer and timeline.
- The timeline starts with less height (30 % instead of 40 %, minimum 200 instead of 300), so that the rows keep theirs and
  the viewer gets what the bars used. The remembered share has a new name, because the old one counted the bars.
- The open tab is filled with the accent color. Every new document tab is announced for 7 s at the right of the tab strip,
  where it covers no control (at the bottom it hid the row volume, which the UI tests caught).
- The summary is saved without asking: next to the project, or next to its video when it was never saved; numbered, never
  over a file. It asks only if that folder cannot be written. Recordings of a project never saved are copied for the
  summary, because saving the original later moves its own.
