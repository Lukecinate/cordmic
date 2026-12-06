# Changelog

All notable changes to CordMic are documented here. Versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.1.3] - 2026-12-06

Fixes the mic gain not staying in sync between the PC and the phone, and the Windows Settings window: the page could
stop short of its content or scroll badly, text was repeated on the Connection and Updates pages, and long status
sentences were cut off in the main window. The wire protocol is unchanged (protocol version 2) and a 1.1.2 peer keeps
working. Android `versionCode` is 29 / `versionName` 1.1.3.

### Fixed
- Settings: a page that needed a scroll bar was laid out for the width it had before the bar appeared. The bar then
  made the page narrower, but the layout was not redone, so text and switches ran under the bar and the scroll range
  was calculated for fewer wrapped lines and ended above the last rows. Pages are now laid out for the width with the
  bar showing, whether or not it is showing, and a layout request that arrives while the page is being laid out is no
  longer dropped.
- Settings: the mouse wheel is handled in one place (`WheelRouter`) with one rule (`WheelPolicy`). The page scrolls from
  anywhere over it; every control in the page, including ones added later at any depth, forwards the wheel, and wheel
  messages that bypass the message loop (some touchpad drivers) are covered too. Only an open drop-down list keeps the
  wheel, and the mic-gain editor keeps it only while it is focused and under the pointer (1.1.1 took the wheel on
  hover, so the page stopped scrolling over it and a stray wheel could change the gain).
- Settings text that repeated itself was removed. Connection: the USB tethering sentence was shown in the Phone row
  three times (status detail, step list, help line); "Connect the phone with USB tethering first" appeared twice, the
  second time in lower case; the long USB paragraph appeared under both USB status and USB connection; the USB status
  line read "Turn off the USB engine", the label of the switch below it; "Phone data: blocked" repeated its title.
  Updates: the download-page link appeared in the update card and as its own row; in Indonesian the card title repeated
  the page title. Wording that only made sense to the developers (hardware gate G-M1, "like 0.7.2") is gone.
- Main window: status sentences of more than two lines (for example "USB tethering is off") were cut off; the text box
  holds three lines now and the window is a little taller.
- Settings: label heights have two extra pixels, and the Delay or stability buttons stack when a caption would not fit,
  so nothing is clipped at 125 to 150 % scaling.
- Mic gain did not stay in sync between the PC and the phone. Both apps stopped updating their gain control once
  the user had touched it, because the control kept keyboard focus and a refresh skipped any control that had focus.
  The PC window and the phone now follow the other device unless the control is being dragged or was edited in the
  last 1.5 s. On the phone, the same check also froze the noise, clarity, auto-volume and front-focus switches.
- A gain change made on the phone before the first PC packet arrived left the two sides at different values for good
  (both revisions were 1, each side ignored the other). A simultaneous edit now resolves the same way on both sides:
  the PC's value wins. The wire format is unchanged and older 1.1.2 peers keep working (they just keep the old tie).
- Phone: a gain change could briefly be reported with its new revision but the old value, so the PC kept the old one.
- Phone: a gain set from the PC is now saved, so the next Start uses what the screen showed.
- Release process: `SHA256SUMS` no longer lists itself with the hash of an empty file.

### Added
- Gain sync tests on both platforms (follow rule, tie rule, revision ordering, wire vectors).
- Tests that fail when a control in any Settings page cannot forward the wheel, when a control class takes the wheel
  on its own, when two visible texts on a page repeat each other (case, spacing and punctuation ignored, every live
  state of the Phone, Phone data, USB status and update rows, English and Indonesian), or when the page layout can come
  out shorter than its content. `CordMic.exe --self-test-ui` now runs the same checks on the real controls (wheel
  hooks, repeated text, cut-off text, rows sticking out, scroll range) at 100, 150 and 200 %.

## [1.1.2] - 2026-12-06

Security fixes from an internal review of the network, pairing and installer paths, and a fix for the phone app
stopping when it is closed. **The wire protocol moves to version 2: phone and PC must be updated together.** A
version 1 peer (CordMic 1.1.1 or older) is refused with an update hint on both sides instead of failing silently.
Android `versionCode` is 28 / `versionName` 1.1.2. Windows builds are unsigned while SignPath is not configured;
verify downloads with `SHA256SUMS`. See [docs/SECURITY.md](docs/SECURITY.md).

### Security
- Phone: a HELLO from any host could move an active stream to that host. The phone now takes control packets only
  from its PC: with a manual address only that address; on USB tethering only the tethering subnet (not the phone's
  own address), and once streaming only the current PC; on Wi-Fi without a manual address no HELLO is followed. The
  phone socket no longer sets `SO_REUSEADDR`.
- PC: the active phone and pairing state were keyed by IP address only, so a second sender on the paired phone's IP
  (another app on the phone, or a spoofed source) could inject audio or end the session. The peer lock, pairing
  challenges and the session are now keyed by address and port.
- Pairing v2: the code is 10 Crockford Base32 characters (50 bits, shown as `ABCDE-FGHJK`) and is stretched with
  PBKDF2-SHA256 at 200 000 iterations (was 6 digits at 20 000, recoverable offline from one recorded exchange in
  minutes; earlier notes calling it slow to guess were wrong). The handshake is mutual (the PC answers with a
  PAIR_CONFIRM, type 9), and both sides derive per-direction session keys. Every packet in a paired session carries
  a 16-byte truncated HMAC-SHA256 tag; untagged, forged, reflected and replayed packets are dropped. Pairing also
  pauses for everyone after 20 wrong answers in 60 s, in addition to 5 per address.
- PC: packets are accepted only when they arrive on the tethering adapter (checked with `IP_PKTINFO`), not just when
  the source address is in its subnet.
- PC: USB network adapters are classified by USB vendor id. Adapters from known network-chip, dock and gadget vendors,
  and adapters not on USB, are no longer treated as the phone. Adapters from unknown vendors get a narrow trust (the
  phone's /32 on that interface) and no route, DNS or network-category changes. Administrators can add phone vendor
  ids in `%ProgramData%\CordMic\phone-usb-vids.txt`.
- Firewall: the rule is bound to the phone adapters with `-InterfaceAlias`, and the installer's `netsh` fallback rule
  admits `127.0.0.1` only instead of the whole local subnet.
- Installer: the SYSTEM task `\CordMic\SetTetherMetric` runs an administrator-only copy of `set-tether-metric.ps1` in
  `%ProgramData%\CordMic\bin` instead of the script in the install folder. The install folder must be named `CordMic`
  and its ACL is reset to Administrators and SYSTEM (full control) and Users (read and execute).
- Android: `AccessoryActivity` starts the microphone only for the system `USB_ACCESSORY_ATTACHED` action, for an
  attached CordMic accessory the app already has permission for; `MicService` checks again before capture.
- Android: the update-status receiver is not exported on Android 10–12 either (it was only on 13+), and an install
  confirmation that resolves to a non-system app is not started.

### Changed
- Protocol version 2 (header byte 2). New packet type 9 PAIR_CONFIRM; paired sessions append a 16-byte tag to every
  datagram. The Python reference receiver speaks version 2 without pairing.
- An existing 6-digit pairing code is replaced: the PC generates a new 10-character code on first start, and the
  phone clears the saved code, so it has to be entered once more. Pairing stays off by default, and the USB
  tethering flow without a code is unchanged.
- A phone with a pairing code set streams only to a PC that completes the pairing handshake, and shows a hint when
  the PC has pairing turned off.
- Unrecognised USB adapters no longer get the mic-only routing and network-category changes; add their vendor id to
  `phone-usb-vids.txt` if a phone is not recognised.
- The troubleshooting script path is now `%ProgramData%\CordMic\bin\set-tether-metric.ps1` (the `tools\` copy
  remains for portable installs).

### Fixed
- Android: closing the app no longer stops the microphone. Swiping CordMic out of the recent-apps list ended the
  streaming session (releases from 0.8.0-beta.1 to 1.1.1 stopped the service on task removal). The session now keeps
  running, the ongoing notification with its Stop button stays, and the system microphone indicator stays on. Back,
  Home and screen off were not affected. Stop in the notification still ends the session and tells the PC. Android
  cannot keep an app running after *Force stop*, or after the system ends the process; in that case the PC reports a
  timeout.
- Android: the microphone service is never restarted by the system without a start request (Android 14 does not
  allow a microphone service to start from the background), and a refused foreground start ends the request instead
  of crashing the app.
- Android: while streaming, the Wi-Fi radio is kept out of power save (a low-latency Wi-Fi lock, plus the
  high-performance lock before Android 14). It has no effect on USB tethering.
- Android: removed the unused `FOREGROUND_SERVICE_CONNECTED_DEVICE` permission.
- Release workflow: the draft job uploads only the APK from the Gradle output, not its `baselineProfiles` folder,
  which made `gh release create` fail for the 1.1.1 tag.

## [1.1.1] - 2026-11-25

Manual mic gain, and a ceiling that keeps the level meter out of the yellow zone. The 1.1.0 podcast chain is
otherwise unchanged. Android `versionCode` is 27 / `versionName` 1.1.1. The wire version stays 1. Windows builds are
unsigned while SignPath is not configured; verify downloads with `SHA256SUMS`. The USB accessory engine remains
Experimental, off by default, and untested on hardware (`UsbEngineGate.HardwareGateGm1Passed` stays false).

### Changed
- Mic gain is now manual, from −24 to +24 dB, default 0 dB. Existing settings migrate to 0 dB. The chain never
  auto-raises gain; peak-aware protection may only turn it down. The limiter and true-peak guard sit at −10 dBFS,
  1 dB below the yellow meter mark (−9 dBFS sample peak on both the Windows and Android meters). Compressor makeup
  is 0 dB. Signed tenths travel in an optional trailing `GainExt` block (older peers keep seeing 0–24, and a
  negative value is sent as 0 in the legacy byte).
- The main window, Settings → Sound, and the phone app show a linked gain knob, slider and numeric dB readout next
  to the level meter. Double-click (or a double-tap on the phone) resets to 0 dB; the wheel and arrow keys move
  0.5 dB (Shift: 0.1 dB). While the control is hovered or focused, the wheel adjusts gain and does not scroll the
  page.

### Fixed
- Release workflow: the tag-push `draft` job ran only when every upstream job succeeded, so with SignPath off (the
  `sign-installer` job skipped) it was skipped too and no draft was created. It now runs when provenance succeeded.
  v1.1.0 was published from that run's unsigned Windows assets plus the locally signed APK; its tag was not moved.

## [1.1.0] - 2026-11-25

Adds a podcast-style voice chain in front of noise reduction in every preset. It is on by default and can be turned
off with one switch. Wire version stays 1. Android `versionCode` is 26 / `versionName` 1.1.0. Windows builds are
unsigned while SignPath is not configured; verify downloads with `SHA256SUMS`. The USB accessory engine remains
Experimental, off by default, and untested on hardware (`UsbEngineGate.HardwareGateGm1Passed` stays false).

### Added
- Podcast voice chain, before noise suppression, in every noise setting. On the phone it covers Off / Light / Strong;
  in PC Studio it covers Balanced / Whisper / Maximum and runs in front of RNNoise. It runs on one side only, never
  both. Stages:
  gated AGC toward about −17 dBFS RMS, which holds its gain in pauses and never lifts the room floor above −52 dBFS;
  dynamic EQ (80 Hz high-pass, dynamic cut around 250 Hz, dynamic de-ess around 6.5 kHz);
  soft-knee 3:1 compressor with program-dependent release;
  look-ahead brickwall limiter at −1 dBFS (1.0 / 1.5 / 2.0 ms look-ahead by preset);
  spectral dereverb (exponential late-reverb model per STFT bin, Wiener-style gain with a floor);
  dialog isolation (voice-band VAD and speech-presence mask).
  Dereverb and dialog isolation share the existing noise-suppression STFT and its smoothing. Each bin keeps the
  deeper of the noise and voice masks, never their product, which avoids double masking. A thin true-peak guard
  after noise suppression keeps NS gain changes from clipping. Details, per-preset parameters, latency and CPU cost
  are in `docs/dsp/podcast-chain.md`.
- Setting **Noise & voice → Podcast voice chain** (default on). Off restores the 1.0.0 processing. The PC tells the
  phone with PING flag bit 7 (`FlagChainOff`); older phones ignore it and older PCs never set it.
- CPU watchdog: when the chain needs more than 30 % of real time for 1.5 s, dereverb and dialog isolation are
  dropped for the session.

### Changed
- Added latency at 48 kHz: Off +1.0 ms; Phone – light +1.5 ms, or +6.9 ms on phones where the platform noise
  suppressor is used (dereverb and dialog need the STFT); Phone – strong +2.0 ms; PC Studio +7.4 ms.
- With the chain on, PC Studio's B3 auto volume no longer adds gain after RNNoise, because the chain's AGC levels the
  voice first. With the chain off, B3 behaves as in 1.0.0 and its saved start gain is kept.
- Settings schema 2 → 3: files from 1.0.0 and earlier load with the podcast voice chain on. All other saved values
  are kept. The 0.7.0 automatic-update migration still runs only for schema 1 files.

### Fixed
- The release workflow no longer fails when SignPath is not configured. The
  SignPath jobs run only when the repository variable `SIGNPATH_ENABLED` is
  `true`; otherwise they are skipped and unsigned packaging, provenance, and
  (on a tag push) the draft release still complete. Enabling SignPath later
  does not change the pinned action, environment, or approval path.

## [1.0.0] - 2026-11-23

First supported stable release after 0.7.2. The version is 1.0.0, not 0.8.0, because 0.8.0 would imply that the USB accessory (AOA) hardware gates had passed. They have not. Wire version stays 1. Automatic mode still uses USB tethering. The direct USB engine introduced in the 0.8.0 betas remains Experimental, off by default, and untested on hardware. `UsbEngineGate.HardwareGateGm1Passed` stays false. Android `versionCode` is 25 / `versionName` 1.0.0.

Windows builds are unsigned, as previous stables were, while SignPath is not configured. Verify downloads with `SHA256SUMS`. The in-app updater follows GitHub `/releases/latest` and offers 1.0.0 to 0.7.2 and to 0.8.0-beta users. Settings files from 0.7.2 and the 0.8.0 betas load in this release.

### Fixed
- Settings pages on the Windows app did not scroll with the mouse wheel when the cursor was over labels, toggles, buttons, or row panels. A process-wide wheel filter now forwards the wheel to the page (unless a combo box is dropped down). Page Up and Page Down also scroll. This was the usual case on a shorter window or a 14-inch laptop, where the Connection page is taller than the Settings window.

### Security
- Official NSIS used to build the installer is 3.13 (SHA-256 of the official zip is verified in `tools/release/install-nsis.sh`). 3.12 fixed CVE-2026-42171 (SYSTEM installer temp-directory fallback in 3.06.1–3.11); 3.13 also includes the nsExec crash fix.
- Self-contained Windows builds pin the .NET runtime to 8.0.34 (SDK 8.0.428 in CI) so the November 2026 runtime patches are in the shipped executable. `dotnet list package --vulnerable --include-transitive` reports no known vulnerable NuGet packages from current sources.
- The updater refuses non-HTTPS asset and SHA256SUMS URLs, and URLs that carry user-info. SHA-256 verification after download is unchanged.
- CI includes a CodeQL workflow pinned to `github/codeql-action` v4.39.4 (`1bd86f2fdb4b86187fa4059f16f31a3202acc9ea`) for C# and Java/Kotlin, and a secret-scan step on every CI run.

### Changed
- Test-only: coverlet.collector 10.1.0 → 10.1.1 (not shipped).
- Timing-sensitive transport tests added after 0.8.0-beta.3 stay in the non-parallel `cpu-timing` collection, and Gradle junit-bom module pins stay in place. Product behaviour on the tethering path is unchanged.
- OSV findings on `android/gradle/verification-metadata.xml` are build-time Android Gradle Plugin / Kotlin plugin transitives (Guava, Netty, Bouncy Castle, and others). They are not packaged in the APK. A Kotlin upgrade large enough to clear them would pull a beta plugin and is not taken in this stable. See `docs/research/2026-11-23-major-release.md`.

## [0.8.0-beta.3] - 2026-11-21

Pre-release of supply-chain pins, extra fuzz coverage, and Windows CI test fixes.
This is not the latest stable release: 0.7.2 stays current for automatic updates.
Install only if you want to test these changes. Wire version stays 1. Android
`versionCode` is 24 / `versionName` 0.8.0-beta.3. The release APK is signed with
the same key as 0.6.1–0.7.2. The Windows installer is not Authenticode-signed.

The USB accessory route stays experimental and off by default. Automatic mode still
uses USB tethering until hardware gate G-M1 is decided. Gate H remains unticked.

### Changed
- CI restores .NET projects in locked mode (`packages.lock.json` for the app and tests).
  Gradle dependency verification metadata (SHA-256) is committed. The Windows packaging
  job installs official NSIS 3.11 after checking its SHA-256; a package-smoke job
  compiles the installer script without SignPath.
- CI can assemble an unsigned release APK with `-PcordmicSkipSigning=true` (no keystore
  on the runner). The .NET test suite also runs on windows-2022.

### Added
- Extra route-controller chaos cases and transport/Android frame-decoder fuzz (split
  feeds, sequence wrap, max payload, keepalive-only soak). Longer runs still use
  `CORDMIC_FUZZ_MS`.
- Windows CI test fixes so `test-windows` on windows-2022 can pass: LF-pinned
  manifest test vectors, newline-agnostic source inspections, temp-path reports
  instead of `/tmp`, and high-resolution pacing for 5–10 ms loopback cadences
  (Windows timer ticks are often ~15 ms). Studio still requires ≤1 processor miss;
  a late test thread is not treated as a product failure.

## [0.8.0-beta.2] - 2026-11-21

Pre-release of the 0.8.0 USB engine seam, Auto safety, and release tooling. This is not the latest
stable release: 0.7.2 stays current for automatic updates. Install only if you want to test these
changes. Wire version stays 1. Android `versionCode` is 23 / `versionName` 0.8.0-beta.2. The release
APK is signed with the same key as 0.6.1–0.7.2. The Windows installer is not Authenticode-signed.

The USB accessory route is experimental and off by default. Automatic mode still uses USB tethering,
like 0.7.2, until hardware gate G-M1 is decided. Testers can turn the USB engine off from Settings,
with `--no-usb-engine`, or with `%ProgramData%\CordMic\disable-usb-engine`. Settings can copy
sanitized diagnostics (IP addresses and Windows user names removed; voice recordings are never
included).

### Added
- Probe tools and an INF-only accessory binding for review. USB and MIDI routes stay behind a local
  experimental opt-in. Unsigned catalogs are never installed.
- USB transport seam: length-prefixed frames with CRC32C, resync after header or CRC errors, a
  simulated pipe, and a fault-matrix, fuzz and short soak suite. Longer fuzz and soak runs stay
  optional (`CORDMIC_FUZZ_MS`, `CORDMIC_SOAK_MS`).
- Android accessory endpoint with a matching frame codec, a bounded accessory link, and status
  strings (EN/ID). MIDI is not in the production app.
- AOA handshake (requests 51–53) and WinUSB pipe policy defaults, tested against a simulated
  control channel. Real WinUSB I/O remains a hardware check.
- Route controller for Auto safety: a ready tethering path is left alone, USB is attempted at most
  once per plug-in, a failure after START asks for a replug then falls back, and a phone is skipped
  after three failed sessions (cleared by Try USB again).
- Settings → Connection: USB mode (Automatic stays on tethering; USB is labelled experimental),
  Turn off the USB engine, Try USB again, Set up USB connection, and Copy sanitized diagnostics.
- Audio quality gates are config-driven and marked provisional until a widened bench and at least
  three recordings of five minutes or more are collected. The latency budget is median ≤ tethering
  + 2 ms and p95 ≤ tethering + 10 ms. “Replug needed” is a beta-exit failure (target 0 in 30 armed
  sessions; more than 1 blocks the gate).
- Release chain documents and scripts: code-signing policy, a SignPath application draft that is
  not submitted, a keystore backup procedure, `RELEASING.md` (deputy still a placeholder), an
  incident and rollback runbook, and a dry-run timing note. Offline manifest signing stays manual.
  The updater will require a signed release manifest once K1/K2 public keys are embedded; until
  then the SHA-256SUMS path is unchanged. GitHub Actions are pinned by full commit SHA.
- Optional accessory-binding helper verbs. The catalog signature is checked on a staged copy.
  Unsigned packages are refused. This build has no SignPath-signed catalog, so Set up USB
  connection refuses to install.
- Gate H hardware checklist (`docs/release-checklists/0.8.0.md`), still unticked.

### Fixed
- `windows-app/build.sh` creates `dist/` before NSIS runs, so a clean tree no longer fails with
  “Can't open output file”.
- The Studio processor delivery test keeps the same miss threshold (at most one miss in 3 s) but
  busy-waits to the 10 ms pull cadence and retries only when the test thread itself was late.
- Discovery HELLO probes in the UDP receiver now use `Environment.TickCount64` for the 1 s
  interval, so a wall-clock jump cannot fire a probe storm.

### Known limits
- Hardware gate G-M1 is not decided. Automatic mode does not attempt the USB accessory route.
- Real WinUSB streaming, unplug/replug, latency versus tethering, and the widened test bench
  (non-Samsung phone, Windows 10 and Windows 11, Memory Integrity on) have not been run yet.
  Audio thresholds stay provisional until at least three recordings of five minutes or more
  are collected. “Replug needed” has no field count yet.
- The optional accessory catalog is unsigned in this build, so USB setup is refused.
- SignPath application, offline release keys (K1/K2), and an O1 attestation cost ceiling are
  maintainer actions and have not been done. Company and managed-PC deployment is unsupported
  until a later review.
- Gate H is unticked. This pre-release must not be treated as 0.8.0 stable.

## [0.8.0-beta.1] - 2026-11-21

Pre-release of the 0.8.0 M0 field fixes. This is not the latest stable release: 0.7.2 stays current
for automatic updates. Install only if you want to test these fixes. Wire version stays 1.
Android `versionCode` is 22 / `versionName` 0.8.0-beta.1. The release APK is signed with the same
key as 0.6.1–0.7.2. The Windows installer is not Authenticode-signed.

### Fixed
- **Orb double-click and click-while-searching stopped listening.** A second click within 600 ms, and a
  `DoubleClick`, is ignored. While the PC is still searching for the phone, a click opens the tethering steps
  instead of stopping. If listening was stopped while no phone was present, CordMic listens again when the
  phone becomes ready. An explicit stop while already streaming is left alone. Every change is logged with
  its source (`listen on (orb)`, `listen off (tray)`, `listen on (auto: phone ready)`).
- **Early-session underruns and drift on a known phone.** The last converged jitter target and clock drift are
  remembered per phone (model plus a salted hash of an install id; the raw id is never stored; at most 32
  phones, LRU) and used to start the next session (target 10–40 ms, drift ±1,000 ppm). In the first 60 seconds
  the target rises after two underruns in 30 seconds. The log records `seed: target=…, drift=…ppm (from history|default)`.
- Trailing spaces in USB and adapter names are trimmed before they are logged or shown.
- *Stop using phone data…* is disabled, with "Connect the phone with USB tethering first", when no tether
  adapter is present, so it no longer prompts for elevation with nothing to fix. The script logs `no tether adapter`.
- The auto-updater ignores GitHub pre-releases (the `prerelease` and `draft` flags, and tags such as
  `0.8.0-beta.1`). It no longer treats a pre-release tag as the matching stable version, so a later 0.8.0
  stable release can still be offered.

### Added
- **Self-verified mic-only protection** on the PC: without administrator rights the app reads
  `IgnoreDefaultRoutes` and the metric (IPv4 and IPv6), default routes `0.0.0.0/0` and `::/0` on the tether
  interface, DNS on that interface, and the best IPv4 and IPv6 interface. *Settings → Connection* shows
  *Phone data: blocked* or *Phone data: not blocked* with the failing item. The log records
  `mic-only: ignoreDefault=…, defaultRoutes=…, dns=…, metric=…` on change.
- The Android app sends BYE when the task is swiped away or the service is destroyed, and logs the stop reason
  (`task-removed`, `destroy`, `notification`, `stop`).

## [0.7.2] - 2026-11-14

Fixes the Settings window crash of 0.7.0/0.7.1, explains on both devices why USB tethering is not up, and keeps the
PC's internet off the phone's mobile data. Android `versionCode` is 21 / `versionName` 0.7.2. Wire version stays 1.
The release APK is signed with the same key as 0.6.1–0.7.1. The Windows installer is not Authenticode-signed.

### Fixed
- **Settings window crashed on open** (0.7.0, 0.7.1) with a null reference: setting `AutoScroll` in the page
  constructor ran a layout pass before the labels existed. Labels are created first and every layout handler in the
  app is behind a `LayoutGate` (refused until the control is built and while a pass is running). The main window's
  rebuild on a language or DPI change uses the same gate.
- If the Settings window ever fails to open, CordMic logs `settings window failed: …` and shows a message instead
  of closing.
- **Tray "Check for updates" did nothing in 0.7.1** because it opened Settings first. The check now starts before the
  window opens, and an available update is downloaded from the tray directly.
- A Samsung "Mobile USB Composite Device" (phone charging or file transfer) is no longer mistaken for a tethering
  device by the new diagnosis.

### Added
- **Tethering status (Windows).** A read-only USB scan (SetupAPI, no administrator rights) tells apart: phone on USB
  with tethering off, tethering device with a driver error (with the Windows problem code), adapter without an
  address yet, and nothing on USB. Shown in the main status line and in *Settings → Connection → Phone* with EN/ID
  steps, including the Samsung path (*Settings › Connections › Mobile Hotspot and Tethering › USB tethering* or the
  USB notification) and "keep the phone unlocked". The log records the state at start and on every change,
  including `tether adapter: none`; no addresses are logged.
- **USB state (Android).** The sticky `USB_STATE` broadcast tells apart *only charging* (cable connected, tethering
  off), *no USB cable* and *tethering starting*; the status text names the exact menu path. *Open tethering
  settings* tries `Settings$TetherSettingsActivity`, `TetherSettings`, wireless settings, then Settings, and shows
  the path when only a general screen opened. CordMic still never changes the phone's USB settings.
- **No mobile data through the PC.** The SYSTEM background task now sets *IgnoreDefaultRoutes* on the tether
  adapter, removes its `0.0.0.0/0` and `::/0` routes and sets its DNS to `127.0.0.1` (metric 9999 kept), so the
  PC's internet, DNS and update checks stay on LAN/Wi-Fi. If Windows still routes through the phone, the status shows
  *Phone data in use* and the log a warning; the tray item is renamed *Stop using phone data…*. Opt-out file:
  `%ProgramData%\CordMic\allow-phone-internet`. Uninstall restores the adapters' DNS and default routes.
- Android automatic update checks run only on unmetered networks (manual checks still work).
- `CordMic.exe --self-test-ui [--quiet]` builds the main and Settings windows at 100/150/200% in English and
  Indonesian, writes `ui-self-test.txt` in the log folder and exits 0 (passed) or 1.
- `docs/usb-transport-plan-0.8.0.md`: plan for an Android Open Accessory transport without tethering.

### Tests
- .NET: 372 (was 291; 81 new in `Release072Tests`: layout gate, init order and gating in every form, catalog rows, headless
  page layout for every page at 96–192 DPI and three widths, tethering diagnosis cases and guidance in both
  languages, tray update order, mic-only routing script, receiver subnet policy).
- Kotlin: 65 (was 57; 8 new in `Fixes072Test`: USB state classification and broadcast extras, tethering screen order,
  messages per state, Samsung path in both languages, metered update check, no USB function changes).

## [0.7.1] - 2026-11-14

Windows patch release: fixes the two known limitations of 0.7.0 and every finding of an audit of the 0.7.0 code
(1 high, 10 medium, 8 low). Android `versionCode` is 20 / `versionName` 0.7.1
(version parity only; no Android behaviour change). Wire version stays 1. The release APK is signed with the same
key as 0.6.1–0.7.0. The Windows installer is not Authenticode-signed. 0.7.0 → 0.7.1 is the first update that runs
through the 0.7.0 automatic updater.

### Fixed
- **Text follows the monitor's scale.** The main and Settings windows build their fonts for the DPI of the monitor
  they are on and rebuild them when moved to a monitor with another scale (Windows suggested size and position
  used, old fonts disposed). Previously text kept the size of the first monitor.
- **A downloaded update survives a restart.** The verified update folder keeps a small `ready.json` (version, kind,
  file name, SHA-256). At start CordMic checks that the folder is still private, re-opens the file locked and
  re-hashes it; *Install* is offered right away without waiting for the six-hour check. A missing, changed or
  outdated file is deleted and, with automatic downloads on, downloaded again immediately.
- **Install vs. check race.** A check (timer, button or tray) can no longer run while an update is being installed,
  an install waits for a running check, and a second click cannot start a second installer.
- Only the update notification installs when clicked; other notifications (phone lost, output fallback) no longer do.
- No update events, notifications or log writes after Exit.
- A stuck "Installing" (installer started but CordMic never closed) turns into an error with the download link
  after three minutes, and checks work again.
- Portable update: the helper only waits for the old CordMic if the process ID still belongs to it (start time
  passed with `--started`; 0.7.0 callers that pass only `--pid` are accepted), waits until `CordMic.exe` can be
  written, and a retry after a failed start unpacks into a fresh folder.
- Old update folders and portable `.update-backup-*` folders are removed at start (one hour old, or dated more than
  a day in the future); the ready update is kept.
- Scheduling uses a monotonic clock for the 30-minute re-check, and a last-check time saved while the clock was
  ahead no longer stops automatic checks.
- The application icon and logo are shared, and per-window bitmaps and the tooltip are disposed (no handle growth
  when windows are reopened); download progress posts at most one pending UI update; a gain change made just before
  closing is saved; the unpacked size of a portable zip is counted from the bytes written; the helper closes its log
  before restarting CordMic; the settings migration reads a log that is open in another program; a settings file
  without `Version` is migrated as schema 1.

### Tests
- .NET: 291 (was 255): 36 regression tests in `Release071Tests` (install/check race, double install, notification
  policy, events after dispose, restore after restart including tampered, outdated and non-private folders,
  watchdog, clean-up, monotonic schedule, helper arguments and PID check, font scale and disposal, coalescing, zip
  byte limit, shared log read, missing schema version). Kotlin: 57 (unchanged).

## [0.7.0] - 2026-11-14

Windows usability and updater release, from user feedback that the PC settings were hard to use and that Check for
updates still required a manual download from GitHub. Android `versionCode` is 19 / `versionName` 0.7.0 (version
parity only; no Android behaviour change). Wire version stays 1; 0.7.0 works with 0.6.x and 0.5.4–0.5.7 on the
other side. The release APK is signed with the same key as 0.6.1 and 0.6.2. The Windows installer is not
Authenticode-signed.

### Added
- **Settings window (Windows).** One window with the pages Connection, Sound, Noise & voice, Updates and Advanced,
  replacing the fixed-height settings panel (about 992 px tall at 100%, which went off small screens). Every setting
  has a plain-language label and one help line (English and Indonesian). The page scrolls, the window opens at most
  90% of the work area with a minimum of 560 × 420 logical px, and everything is laid out from the window's DPI
  (100–200%, re-laid out on DPI change). Keyboard: Tab / Shift+Tab, arrow keys inside a group, Ctrl+Tab /
  Ctrl+Shift+Tab or Ctrl+PageDown / PageUp between pages, Esc closes. A focused list or slider no longer changes
  its value when the mouse wheel scrolls the page.
- **Noise reduction as one choice:** Off, Phone – light (recommended), Phone – strong, PC Studio – balanced /
  whisper / maximum. It replaces the separate Noise cancellation and PC Studio lists; the phone mode is kept when a
  Studio option is chosen.
- **Delay or stability:** Lowest delay (jitter Low + output Auto), Balanced (Normal + Auto), Most stable (Safe +
  Stable), with the current phone-to-PC delay. Jitter buffer and Windows output mode moved to Advanced; other
  combinations show a note instead of a selection.
- **Automatic update downloads (Windows), on by default.** CordMic checks at start and about every six hours,
  downloads a newer release in the background with progress, verifies it and asks before installing (notification,
  "● Install CordMic x.y.z" in the tray menu, teal dot on the gear and the Updates page). Settings → Updates has one
  primary button (Check for updates / Update now / Install and restart / Try again), Cancel, a progress bar and the
  steps Download → Verify → Install → Restart. **Update now** downloads, verifies, installs and restarts in one go.
  Optional **Install when I exit CordMic**. Errors are plain sentences with a link to the download page.
- **Portable self-update.** A portable copy (`portable.txt` next to `CordMic.exe`, or no `Uninstall.exe`)
  downloads `CordMic-Portable-<version>.zip`, verifies it against `SHA256SUMS` on the locked handle, unpacks it with
  a path-traversal guard and starts the new `CordMic.exe --apply-portable-update`, which waits for the old process
  to exit, replaces the files with a backup (the executable last), rolls every file back on any failure and starts
  CordMic again. No elevation. A folder that cannot be written falls back to the download page.
- The portable zip now contains `portable.txt` and is written by `windows-app/build.sh`.
- `CordMic.Harness settings-json` and `tools/render/render_settings.py`: labelled HTML/PNG renders of the Settings
  pages from the app's catalog, strings and layout constants (WinForms cannot run on Linux).

### Changed
- **Tray menu** reduced to: status, Open CordMic, Connect / Disconnect, Settings…, Check for updates (or Install
  CordMic x.y.z), Fix phone network priority (only when needed), Open log, Exit. Output device, output mode, jitter
  buffer, Start with Windows and language moved to the Settings window.
- **Main window** keeps the round connect button (now focusable, Enter/Space) and the status lines; the settings
  panel is replaced by a Settings link and the gear. Esc closes, Ctrl+, opens Settings.
- **Updater engine** rewritten (`CordMic.Core/Updates`): one check or download at a time (a second request joins the
  running one), streaming download with progress, 60 s stall timeout, 400 MB cap, cancel at any point, old staging
  folders removed after an hour. Kept from 0.6.1: private randomly named staging folder with a user-only ACL, the
  checksum computed on the same locked handle that is run or unpacked, no downgrade, Authenticode check for the
  VB-CABLE package.
- **Settings schema 2.** On first start of 0.7.0, *Download updates automatically* is turned on unless the log
  shows it was explicitly turned off in 0.6.1 or later; all other settings are kept. The migration runs once.

### Tests
- .NET: 255 (was 228), including the updater against a fake release server (progress, background ready, concurrent
  checks, cancel, checksum mismatch, up to date, no downgrade, declined permission), portable detection, read-only
  folder, missing asset, helper arguments, swap, rollback and zip extraction, settings migration and log-based
  detection, noise/delay choices, catalog strings in both languages, and the Settings layout at 100/125/150/200%
  DPI on several work-area sizes. Kotlin: 57 (unchanged).

## [0.6.2] - 2026-11-13

Audio-quality and robustness release from an analysis of 0.6.1 recordings and logs. Android `versionCode` is 18 /
`versionName` 0.6.2. Wire version stays 1; 0.6.2 works with 0.6.1, 0.6.0 and 0.5.4–0.5.7 on the other side. The
release APK is signed with the same key as 0.6.1. The Windows installer is not Authenticode-signed.

### Fixed
- **Studio Balanced no longer "breathes" in pauses.** WhisperGuard opens only after the signal has been present for
  300 ms (or RNNoise reports voice) and its mix releases over about 200 ms instead of 100 ms. A comfort floor is
  added after Auto volume, 55 dB below the output speech loudness, at most −65 dBFS and never above the room's own
  noise floor minus 10 dB (about −76 dBFS at the −21 LUFS Auto volume target), so pauses never fall to digital silence and the level step between words and
  pauses stays small (all Studio presets).
- **Short holes in Studio output.** The worker now keeps two 10 ms frames ready instead of one (Studio adds about
  40 ms instead of 30 ms; the preset labels say so). A render pull that still finds the buffer short repeats the last
  pitch period at full level for 10 ms, fades over 20 ms and crossfades back over 2 ms, instead of a 2 ms fade to
  silence. Each such pull is counted and logged (`studiounder=`, `studiomiss=`, `studioconceal=` in the stats line).
- **Underrun/overflow bursts on Studio and preset changes.** Changing the Studio preset or Auto volume swaps the
  chain on the worker with a one-frame crossfade, and Studio on/off changes the jitter-buffer limits in place; the
  buffer is rebuilt only when the packet size changes. With Studio on, the drift controller uses half the gain, a
  2 ms dead-band, slews target changes at 2 ms/s and resyncs only above 30 ms, so the worker's 10 ms pulls no longer
  cause ratio swings, resync drops and later underruns.
- **Auto volume.** The noise-floor estimate ignores digital-silence frames; the gain is capped so the boosted floor
  stays at or below −60 dBFS (was −50); the loudness estimate ignores speech frames more than 15 dB below the running
  level (decay tails), which made it read about 2 dB low and over-boost on the 0.6.1 recordings (checked against
  BS.1770 integrated loudness on those recordings and on the LibriSpeech room set); the gain remembered for the next session
  is capped at +15 dB (a session that ended at +30 dB no longer starts there).
- **Statistics after a disconnect.** When the phone times out or says goodbye, the Studio worker pauses and the
  jitter buffer stops concealing (0.6.1 kept concealing and counting for the whole idle period); counters restart
  from zero with the next session. Underrun/overflow rates are re-based when the buffer changes and are never
  negative. Underrun concealment stops after 200 ms of silence.
- **Log on exit.** Queued log lines are written on quit, on a crash, at Windows logoff/shutdown and at process exit.
  The installer asks a running CordMic (0.6.2 or newer) to quit cleanly before closing it.
- **Version stamp.** The build stamps the commit actually built (`0.6.2+<commit>` in the log) and refuses to build
  with uncommitted changes unless explicitly allowed; 0.6.1 showed the previous commit.
- **Android front focus on the AudioRecord path.** When the phone refuses the direction call, CordMic falls back to
  the narrow field dimension (reported as `dir=narrow`, *front focus (narrow field)*) or the default microphone, and
  logs the outcome once instead of on every capture open.

### Tests
- 0.6.2 regression tests for each item (`Fixes062Tests`, `Fixes062Test`): .NET 228, Kotlin 57, all passing.
- The C# release-gate script runs its Python port check with the 0.6.0 guard timing and no comfort floor
  (`PORT_FLAGS`), since 0.6.2 changes both on purpose.

## [0.6.1] - 2026-11-13

Security and robustness release from a concurrency and security audit of 0.6.0. Android `versionCode` is 17 /
`versionName` 0.6.1. Wire version stays 1. With the new pairing code off (the default), 0.6.1 works with 0.6.0 and
0.5.4–0.5.7 on the other side; a phone older than 0.6.1 cannot answer a pairing code, so leave the option off when
one is in use. The release APK is signed with the same key as 0.6.0. The Windows installer is not
Authenticode-signed.

### Security
- **PC accepts only the USB tethering phone.** The receiver handles packets only from `127.0.0.1` and the subnet
  of the detected USB tethering adapter, and locks to the first phone that streams: audio, PONG and BYE from other
  addresses are ignored until that phone stops or says goodbye. Untrusted senders get no reply and are reported
  once in the status line and the log (rate-limited).
- **Narrower firewall rule.** *CordMic (UDP 50005)* is now created for the *Private* profile and `127.0.0.1` only.
  The SYSTEM task marks the tethering network as *Private* and limits the rule to its subnet on every network
  change and on install or upgrade (before: local subnet, all profiles).
- **Optional pairing code** (*Require a pairing code on the phone*, off by default). The PC shows a 6-digit code;
  the phone enters it once under Settings and answers a single-use challenge with an HMAC-SHA256 proof (PBKDF2 key,
  the code never travels). Five wrong answers pause pairing from that address for 60 s.
- **Downloaded installers cannot be swapped before launch.** Update and VB-CABLE setups are verified in memory,
  written to a per-run folder with a random name and a user/SYSTEM/Administrators-only ACL, and kept open with
  write and delete sharing denied, hash checked on the same handle, until the started process has opened them.
  The VB-CABLE setup must also carry a valid Authenticode signature from VB-Audio. The PowerShell VB-CABLE path
  stages in the Administrators-only `%ProgramData%\CordMic` instead of `%TEMP%`.
- **Elevated helper paths.** The cable helper uses `%ProgramData%\CordMic` only when it is a real folder owned by
  Administrators, creates its backup with `CreateNew`, and writes its log there (`cable-helper.log`).
- **Android.** With a manual PC address the phone accepts control packets only from that address; in automatic
  mode settings (PING) are taken only from the PC it streams to.

### Fixed
- **Optimize VB-CABLE no longer freezes the window.** The elevated helper is awaited off the UI thread; the button
  shows progress and turns into *Stop waiting* (the helper itself finishes on its own; it cannot be killed from the
  non-elevated app). Waiting ends after 2 minutes.
- **Auto update asks first.** Automatic checks only download and verify the update and then show *Update ready*;
  installing starts from that notice or the button. Declining UAC keeps the update ready. If a silent install
  fails, the installer starts CordMic again.
- **Android wakelock.** The stream wakelock is renewed every 30 minutes (1 h timeout) while streaming instead of
  lapsing after 12 hours.
- **Android Stop→Start.** A new session waits for the previous capture thread to release the microphone instead of
  briefly reporting *Microphone failed*.
- **Android update flow.** The install-status receiver lives on the application context, so rotating or leaving the
  screen during an update no longer loses the install prompt; a second download cannot start while one runs; the
  APK is staged under a fixed name via a temporary file.
- Studio noise reduction: no native access after dispose (the chain is freed only when the worker has exited);
  jitter-buffer reconfiguration is serialised; audio headers are fully validated (codec, frame count 1–1920,
  format) before use; the receive thread survives unexpected exceptions and logs them.
- Logging from the audio threads goes through a bounded queue (4096 lines, drops counted) written by a background
  thread; repeated per-packet messages are rate-limited.
- Settings are saved through a unique temporary file, flushed and swapped with a `.bak` copy; a corrupt file is kept
  as `.bad-<time>` and the backup is loaded.
- Receiver and renderer stop: sockets are closed before joining threads, and a thread that does not exit in time is
  logged and its native resources are left alone instead of freed under it.

### Tests
- 15 new Windows regression tests (sources, peer lock, pairing vector and replay, malformed audio, concurrent
  reconfiguration, dispose, bounded log, settings recovery, private folders, zip-slip). The two wall-clock CPU tests
  now assert deterministic work counts and zero allocations; timings are printed only. Test packages updated
  (no vulnerable transitive packages remain).
- 7 new Android unit tests (pairing vector shared with the PC, control-packet filter, wakelock schedule, staging name).

## [0.6.0] - 2026-11-11

Packet-loss concealment by pitch repetition, drift correction by resampling, and an optional PC Studio noise
reduction based on RNNoise. Android `versionCode` is 16 / `versionName` 0.6.0. Wire version stays 1: the new PING
bit and diagnostics flags are ignored by 0.5.x peers, so 0.6.0 works with 0.5.7, 0.5.6, 0.5.5 and 0.5.4 on the other
side. With Studio off (the default) the phone-side voice processing is the same as in 0.5.7. The release APK is
signed with the same key as 0.5.7. The Windows installer is not Authenticode-signed.

### Added
- **PC Studio noise reduction** (Windows, opt-in, off by default). Presets *Balanced*, *Whisper priority* and *Max*
  in the main window next to Noise cancellation.
  - RNNoise (BSD-3, native `rnnoise.dll`, pinned build) runs at 48 kHz in parallel with a PC copy of the 0.5.7
    Strong suppressor aligned to RNNoise's 960-sample delay. WhisperGuard mixes the Strong output back in while
    RNNoise removes a clearly present signal, so whispers and soft consonants survive. *Max* is RNNoise only.
  - The PC asks the phone (PING bit 5) to send capture without its noise suppression, gate, Auto volume and pause
    expander. Mic gain, Voice clarity and the limiter stay on. The phone's stored settings are unchanged and apply
    again when Studio is off; the phone confirms the bypass in its diagnostics, and the PC shows a notice when an
    older phone does not.
  - Runs on a worker thread with a 10 ms frame, never in the WASAPI callback, with no per-frame allocation. If
    3 deadlines are missed within 1 s, Studio turns off for the session, a notice appears and the phone's own noise
    cancellation is used again.
  - Added latency is about 30 ms (RNNoise 20 ms plus the 10 ms worker frame); the presets are labelled `+30 ms`.
- **B3 loudness Auto volume** inside Studio (when Auto volume is on): K-weighted loudness toward −21 LUFS with the
  gain frozen in pauses and a −1 dBFS limiter. The gain is saved and used as the starting point next session.
- **Move-closer hint.** *Move the phone closer (about 15 cm) for a cleaner sound* appears when the estimated
  speech-to-noise ratio stays below 15 dB for 10 s and hides above 18 dB for 10 s.
- **Silenced-microphone warning.** The phone registers an Android recording callback before capture starts and
  reports when Android silences its capture because another app took the microphone. Both apps show a warning.
- **Privacy-sensitive capture** on Android 11+ (AudioRecord via `setPrivacySensitive(true)`, AAudio via
  `AAudioStreamBuilder_setPrivacySensitive` looked up at run time). `VOICE_RECOGNITION` stays the default source.
- **Hidden noise suppression check** (logged only): if the room tone falls more than 8 dB within 2 s of the start
  with no speech, the phone flags `devns=1` in the PC log.
- New PC log fields: `drift=`, `uplc=`, `studio=`, `studiocpu=`, `studiogain=`, `snr=`, `silenced=`, `devns=`.
- `tools/harness/`: the regression harness (developer tool, not shipped). Evaluation data is downloaded at test time
  into a git-ignored cache; EARS clips (CC-BY-NC) are for local evaluation only and are never committed.

### Changed
- **Packet-loss and underrun concealment.** Lost packets and buffer underruns repeat the last pitch period with a
  2 ms crossfade, keep full level for 10 ms and then fade (silent after 30 ms of continuous loss). Unvoiced history
  is attenuated faster so repeated noise does not buzz. This replaces the short decay of 0.5.x.
- **Drift correction.** A cubic resampler driven by a PI controller on the buffer fill replaces the crossfaded
  sample slips; `slip=` therefore stays 0 and `drift=` shows the corrected clock difference.
- Android: the microphone-direction calls (`setPreferredMicrophoneDirection`, field dimension,
  `getActiveMicrophones`) are fully guarded; an exception or an empty list counts as "unknown" and capture continues.

### Release gates (measured on the build machine)
- PLC: vectors match the reference within 2.9e-8 (PLC-1), 0 % loss is bit-identical, single-loss error 1.1e-14,
  largest step 0.0131 vs the tone's own 0.0131, worst loss frame 0.12 ms.
- Resampler: vectors within 2.8e-8 (controller 5e-12); closed loop at 0/±100/±300 ppm with 3 ms jitter: THD+N −87 to
  −97 dB, 0 underruns, fill 1435–1443 samples (target 1440), ratio jitter 10–36 ppm; 8 kHz open loop −64.5 dB;
  11 µs per frame.
- Studio noise reduction on the held-out set (C# code, 7 EARS talkers × 6 DEMAND noises): whisper 20 dB Balanced
  mid loss 3.09 dB, ESTOI 0.935× noisy; Whisper preset mid loss 1.29 dB (20 dB) and 1.79 dB (10 dB); regular speech
  DNSMOS OVRL +0.38 over 0.5.7 Strong at 5 dB and +0.12 at 20 dB (PESQ 3.27 vs 2.97 noisy); Balanced vs Max −0.03;
  OVRL win rate over Strong 91 % (whisper) / 92 % (regular). C# matches the Python reference within 0.01 OVRL.
- Auto volume (B3), 14 room × distance cells: −21.1 to −20.5 LUFS, pause gain change ≤ 0.51 dB mean / 3.9 dB max,
  re-onset −0.4 to +0.9 dB, breathing ≤ +4.4 dB, peaks −1.00 dBFS, PESQ within 0.02 of the reference.
- CPU: Studio chain 0.50 ms mean, 1.23 ms p99.9 per 10 ms frame, 0 bytes allocated and 0 gen-0 collections over
  70 s; Light 0.04 ms; watchdog falls back in 0.65 s when the worker stalls.
- Not met: the plan's ≤ 12 ms latency budget for Studio (measured about 30 ms), so Studio stays opt-in. The
  silenced-microphone and privacy-sensitive checks (AND-1, AND-2) need a phone and were not run for this release.

### Known limitations
- Whispers can end up 2–7 LU below the −21 LUFS target in Studio Auto volume.
- With Balanced, bumps such as a bus or keyboard can still be heard in pauses; Max avoids it.
- Not tested on real phones or on Windows hardware for this release; the Windows build was produced and tested
  with the .NET SDK on Linux.

### Tests
- .NET (189): PLC and resampler vectors ported from the research reference, closed-loop drift through the jitter
  buffer (s16 and float), lost-packet and underrun concealment, RNNoise delay, Studio CPU and allocations, worker
  watchdog, WhisperGuard presets, B3 Auto volume, move-closer hint, Strong delay, diagnostics flags (golden bytes
  shared with Kotlin), Studio PING bit. Timing tests run in a serial collection.
- Kotlin (46): Studio bypass plan, diagnostics flags (same golden bytes as C#), PING Studio bit, guarded
  mic-direction calls with throwing and empty fakes, hidden noise suppression detector.

## [0.5.7] - 2026-11-10

Smoother Strong noise reduction and phone voice-chain diagnostics in the PC log. Android `versionCode` is
15 / `versionName` 0.5.7. Wire version stays 1. The diagnostics are requested by the PC and sent by the phone
only on request, so 0.5.7 works with 0.5.6, 0.5.5 and 0.5.4 on the other side; with an older peer the new log
fields show `-`. The release APK is signed with the same key as 0.5.6. The Windows installer is not
Authenticode-signed.

### Fixed
- **Strong noise cancellation sounded static, robotic or watery on louder speech.** The 0.5.6 Strong filter
  used spectral subtraction with a −26 dB floor and fast per-bin changes, so leftover hiss fluttered from
  hop to hop (musical noise), and its noise estimate could follow whispers and s/f/sh sounds and then cut
  them. In a synthetic test (white noise at −50 dBFS with a voiced harmonic signal) about 6 % of per-bin
  gain steps exceeded 8 dB, the RMS step was 4.3 dB and the speech harmonics were cut by 15 dB. With 0.5.7
  the same signal has no steps above 8 dB, an RMS step of 0.7 dB and harmonics at about −6 dB.
  - Each bin now uses a Wiener gain from a decision-directed SNR estimate instead of direct subtraction.
  - The Strong floor is −15 dB (was −26 dB), so a little natural background remains instead of a
    fluttering near-silence. Light stays at −10 dB.
  - Gains are smoothed across neighbouring bins and over time, opening faster than they close.
  - The noise estimate is computed on smoothed power, follows quieter passages within a few tens of
    milliseconds and otherwise rises only about 3 dB/s, so speech, whispers and fricatives do not train it.
  - While the band above 3 kHz is clearly above its noise level, those bins are kept at −4.4 dB or higher.
    A synthetic fricative or whisper burst over −55 dBFS hiss now passes Strong within 1 dB (was −25 dB).
  - The Light filter uses the same estimator and is also steadier.

### Added
- **Phone diagnostics in the PC log.** The stats line now ends with `floor=` (the phone's background level
  before the mic gain, prefixed with `~` until a pause has been measured), `gate=` (`open` / `closed`),
  `agcgain=` (current Auto volume makeup, or `off`) and `exp=` (current pause expander gain). The PC sets a
  new request bit in the PING settings block; a 0.5.7 phone then adds a 6-byte block (magic `0xC7`, with a
  check byte) between the device name and the settings block of its PONG. Phones that do not know the bit
  ignore it, and PCs that do not set it receive the 0.5.6 layout. The values go only to the connected PC.

### Changed
- The PC no longer resets the phone's reported direction, mic count and settings revisions when an audio
  packet updates the noise / AGC flags.
- Android: the noise cancellation help text mentions that Strong keeps some background and protects
  whispers and s/f sounds.

### Tests
- .NET (149): Strong gain flutter (RMS per-hop step, share of steps above 8 dB, per-bin spread, harmonic
  gain) at two noise levels, Light flutter, Strong noise-only floor, fricative and whisper retention with
  no noise-estimate drift afterwards, diagnostics block golden bytes, PONG with and without diagnostics,
  empty-name and unmeasured-floor cases, request bit compatibility, stats line fields.
- Kotlin (39): the same flutter, floor, fricative and whisper checks on the Android chain, diagnostics golden
  bytes (identical to C#), PONG layout with and without the request, PING request flag, and the chain's
  reported floor, gate, AGC and expander state.

## [0.5.6] - 2026-11-10

Less hiss and less static. The phone's gate and noise floor no longer depend on the mic gain, the floor
is tracked for the whole session, pauses between words are lowered, and the PC jitter buffer no longer
produces a hard step when it runs dry or trims a burst. Android `versionCode` is 14 / `versionName` 0.5.6.
Wire version stays 1 and the protocol is unchanged, so 0.5.6 works with 0.5.5 and 0.5.4 on the other
side (the phone fixes apply with any PC version, the PC fixes with any phone version). The release APK is
signed with the same key as 0.5.5. The Windows installer is not Authenticode-signed.

### Fixed
- **Hiss was boosted when the mic gain was raised.** The Auto volume gate compared the level after the
  user gain with a floor measured before it. At +10 dB or more, steady room noise or mic hiss crossed the
  open threshold and AGC lifted it by up to +18 dB. The gate and the floor now both use the signal before
  the user gain.
- **The noise floor was measured only once.** 0.5.5 took the RMS of the first two seconds after Start,
  which included any speech in that window and never followed later changes (a fan, a different room).
  The floor is now tracked continuously: it follows quiet passages down within about 0.3 s and rises at
  most 1.5 dB/s in pauses (0.5 dB/s while the gate is open, so sustained speech does not lift it). The gate
  keeps the previous offsets (open about +10 dB, close about +4 dB above the floor) and now holds open for
  200 ms so word endings are not clipped.
- **AGC makeup lifted the noise floor along with quiet speech.** Makeup gain is now limited so the tracked
  floor stays at or below −52 dBFS after gain. The fixed cap still applies until a pause has been observed.
- **Clicks when the PC jitter buffer ran dry.** An underrun ended on a hard step to silence and playback
  resumed on another hard step. The buffer now fades from the last sample to silence over 2 ms and ramps
  back in over 32 samples.
- **Clicks when a burst was trimmed.** After an overflow drop the next packet was faded in from zero,
  which is itself a step from the previous sample. It now ramps from the last played sample.
- **Zipper noise on live gain changes.** A new Mic gain value now ramps over about 20 ms instead of
  applying in one sample.

### Added
- **Pause expander.** While the gate is closed the output is lowered by about 6 dB with Light noise
  cancellation and about 12 dB with Strong (Off leaves pauses unchanged). It opens in about 5 ms and
  releases over about 150 ms. It follows the selected noise mode even when Light uses the phone's own
  suppressor, so the default setup also benefits.
- **Adaptive jitter target on the PC.** When two underruns occur within 10 seconds, the target (and the
  overflow limits with it) is raised by one packet (5 ms), up to three packets above the preset. After
  60 seconds without an underrun it steps back down by one packet. The `jtarget` field in the stats line
  shows the target in use.

### Changed
- The Noise cancellation help text on the phone mentions the pause attenuation.
- New tests: pre-gain gating with raised gain, expander depth per mode, gain ramp, AGC with a tracked floor,
  underrun fade and resume, overflow splice continuity, and the adaptive target (.NET 138 tests, Kotlin 32).

## [0.5.5] - 2026-11-09

Front focus that can actually take effect, an AGC gate that follows the measured noise floor,
quieter overflow at a 2.7 ms render period, in-app updates, live two-way settings, and an
optional official VB-CABLE download. Android `versionCode` is 13 / `versionName` 0.5.5.
Wire version stays 1; 0.5.5 works with 0.5.4 peers (extra sync bytes are ignored by older
phones and are only appended to PONG after a 0.5.5 PC advertises them). The release APK is
signed with the same key as 0.5.4. The Windows installer is not Authenticode-signed.

### Added
- **Front focus (higher latency).** AAudio has no microphone-direction API, so an explicit
  option switches capture to AudioRecord and applies `setPreferredMicrophoneDirection`. The
  first PING now carries a non-zero control sequence so desktop defaults are applied on
  connect. The Detected line reports the phone’s real direction (front / unsupported / off).
  Samsung phones that returned zero mics from `getMicrophones` also count built-in input
  devices and `AudioRecord.getActiveMicrophones` after capture starts.
- **In-app updates** on the phone and the desktop: Check for updates, plus an optional Auto
  update toggle (off by default). CordMic reads the latest GitHub Release for
  `Lukecinate/cordmic` over HTTPS (unauthenticated, at most at launch and about every six
  hours, no telemetry), verifies the asset against a `SHA256SUMS` file, and never downgrades.
  Android also requires the APK signing certificate to match the installed app before a
  `PackageInstaller` session (you still tap Install once; “install unknown apps” may be
  requested). Windows downloads the setup executable, verifies its hash, and runs it with
  `/S`; UAC or SmartScreen may still appear.
- **Install VB-CABLE** without visiting the website. The Windows installer has an optional
  task (checked by default when no CABLE device is found) and Settings has a matching button
  when no cable is detected. Both download
  `https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip` over HTTPS, verify
  the pinned SHA-256, check the Authenticode signer when possible, and launch VB-Audio’s own
  `VBCABLE_Setup_x64.exe`. The official package documents no silent switch, so that setup UI
  is shown. On failure the official page is opened. VB-CABLE binaries are never redistributed.
  A reboot may be required afterward.
- A speech-level warning when talk stays below about −40 dBFS after gain.

### Changed
- Auto volume’s gate follows the measured pause floor (about +10 dB to open) instead of a
  fixed −42 dBFS. Makeup gain can reach +24 dB when speech is far below −18 dBFS; pauses
  still release toward unity so hiss is not held up. After an upgrade from 0.5.3/0.5.4, a
  one-shot gain nudge is allowed when speech remains that quiet.
- Light and Strong noise cancellation are distinct at normal speech level: Light still prefers
  the platform suppressor (or a milder STFT); Strong uses only the deeper STFT.
- At a single-packet WASAPI period (about 2.7 ms) the jitter target is three packets (15 ms)
  and the drift-lock cap still starts at ±150 ppm, rising toward ±800 ppm when a standing,
  still-growing error of up to about 25 ms is pegged.
- Settings that both sides can change are applied live, with a per-setting sequence and origin
  so the latest edit wins and echoes are ignored. A focused, dragged, or open control is not
  overwritten. Capture-path changes reopen the engine with a short gap.

### Fixed
- Desktop Front focus could stay checked while the phone reported the direction as unsupported,
  because the first PING used control sequence 0 (ignored by the phone).

## [0.5.4] - 2026-11-08

Front-facing capture by default, per-phone auto-tuning, a quieter AGC that actually reaches its target,
and a drift lock that can follow a larger clock offset without overflowing a short WASAPI period.
Android `versionCode` is 12 / `versionName` 0.5.4. Wire version stays 1; 0.5.4 works with 0.5.3–0.4.x
on the other side (older phones ignore the new front-focus bit). The release APK is signed with the
same key as 0.5.3. The Windows installer is not Authenticode-signed.

### Added
- **Front focus** (default on). On the AudioRecord path (Android 10+) CordMic calls
  `setPreferredMicrophoneDirection(TOWARDS_USER)` after the recorder starts. AAudio has no direction
  API, so flagship phones keep the exclusive low-latency path and report the setting as unsupported
  rather than falling back to a slower engine. The preference is a no-op on devices that cannot apply it.
- **Background device detection.** At start-up, when a headset/USB/Bluetooth mic is plugged in or
  removed (`AudioDeviceCallback`), and again when a session starts, the phone probes API level, model,
  built-in mics, AAudio low-latency/exclusive, platform NS/AGC/AEC, the direction API, input presets,
  native rate and burst, stereo capture, and the first seconds of input level. There is no polling loop.
  The probe stays on the device (no network or telemetry). Only a short capability summary plus the
  model name is sent to the PC over the existing link.
- **Optimize automatically** (default on) and a **Re-detect** action on the phone. Auto mode picks
  AAudio exclusive when it is granted, otherwise shared AAudio, otherwise AudioRecord; uses the Voice
  recognition preset (not Voice communication, which would stack a second NS/AEC/AGC); turns Front
  focus on; uses Light noise cancellation (the platform suppressor when it is available, otherwise
  CordMic’s own Light STFT); and sets a starting gain from the measured level. A value the user has
  already chosen is never overwritten (the same rule as the PC output mode). Existing 0.5.3 settings
  are treated as user-chosen after upgrade.
- A read-only **Detected:** line on the phone and in Windows Settings (from the PONG summary), for
  example `Detected: SM-S721B · AAudio exclusive, 3 mics, front focus`.

### Changed
- Auto volume now follows an RMS envelope (~40 ms) instead of the instantaneous peak, with a slightly
  faster rise, so typical speech settles near −18 dBFS. The silence gate (~−50 dBFS) and −1 dBFS
  limiter are unchanged.
- The drift-lock cap starts at ±150 ppm and can rise toward ±800 ppm when a standing clock error
  lasts more than about half a second. The jitter buffer’s hard cap is the target plus five render
  periods (35 ms at a 2.7 ms callback) so a short exclusive period has burst room.
- Extended PING bit 6 is front focus. PONG flag bit 5 reports the requested setting; byte 3 still
  encodes the engine in the low two bits and now also carries a direction code and the mic count.
  Older readers continue to see AAudio from flags bit 2.

### Fixed
- Windows Settings controls no longer snap back to a stale phone echo while you are moving them
  (sliders apply on release with a short debounce; dropdowns are not rebuilt when the device list
  is unchanged).

## [0.5.3] - 2026-11-08

Microphone quality: less static, less mud, and a conservative output level that games and Discord
can accept without the mic slider near maximum. Android `versionCode` is 11 / `versionName` 0.5.3.
Wire version stays 1; 0.5.3 works with 0.5.2, 0.5.1, 0.5.0 and 0.4.x on the other side (older phones
keep the previous on/off noise-cancellation bit and ignore the new options). The release APK is signed
with the same key as 0.5.2. The Windows installer is not Authenticode-signed.

### Fixed
- **Drift lock no longer hunts.** The 0.5.2 controller skipped or inserted a raw sample whenever the
  standing depth sat outside a one-period band, at up to one slip per packet (~100/s on a 2.7 ms
  period). Field logs showed about 5,000–6,000 slips/min and frequent underruns — periodic clicks
  that settings could not remove. 0.5.3 uses a slow PI controller with a 3 ms (or 0.75-period)
  deadband, capped at ±150 ppm, and crossfades each skipped or inserted sample over 32 frames.
- **Spectral noise suppression no longer uses a rectangular, non-overlapping FFT.** The previous
  256-point gate (5.33 ms, 16-sample edge fade only) produced musical noise. Light and Strong now
  use a Hann window, 50 % overlap (hop 128, 2.67 ms), temporally smoothed gains, and a floor of
  −14 dB (Light) or −20 dB (Strong) instead of muting bins.
- **AGC no longer boosts silence.** The previous detector never went below unity gain and had no
  noise gate, so hiss rose by up to +24 dB. Games that use an open-mic threshold then keyed on
  that hiss. Auto volume now targets −18 dBFS, caps AGC at +12 dB, allows downward gain when the
  user gain is already hot, and holds unity during silence.
- **Hot peaks are limited at −1 dBFS without tanh.** The previous cubic-knee + tanh limiter sat at
  about −0.5 dBFS and added distortion on loud speech.
- **PLC and overflow splices fade** instead of jumping to digital silence or dumping a packet edge.

### Changed
- Default mic gain on new installs and after **Reset audio settings** is +6 dB (a saved +12 is left
  alone until you reset). Speech sits near −18 dBFS; peaks stay at or below −1 dBFS.
- Voice clarity (default on): 120 Hz high-pass, a gentle low-shelf cut around 220 Hz (−5 dB), and a slight
  presence lift around 3 kHz.
- Noise cancellation is Off / Light / Strong (default Light). Light uses Android’s platform
  `NoiseSuppressor` when the capture session exposes one; otherwise it uses the light STFT.
  Strong always runs the STFT (and the platform suppressor as well, when available).

### Added
- Settings: noise cancellation Off / Light / Strong, Voice clarity, Auto volume, and Reset audio
  settings (Windows and Android).
- Extended ping flags (bit 5 = extended, bit 2 = voice clarity, bits 3–4 = mode) so a 0.5.2 phone
  still sees the original NC/AGC bits.

### Notes for Discord, Zoom and games
CordMic’s output is meant to be used with the other app’s mic volume around 50–60 %, not 95 %.
In Valorant: Input Device = CABLE Output, Mic Volume about 50–60 %. If you use Automatic open-mic
instead of Push-to-Talk, raise the sensitivity threshold; a value near 90 will open on remaining
hiss. Discord Input Volume similarly around 50–60 %.

Offline quality checks (1 kHz tones and jitter-buffer sine playback) are summarized in the GitHub
release notes.

## [0.5.2] - 2026-11-07

Shorter, more stable Windows playback on VB-CABLE, and the app applies the
useful VB-CABLE device format itself instead of asking for a manual Sound
control-panel change. Android `versionCode` is 10 / `versionName` 0.5.2. Wire
version stays 1; 0.5.2 works with 0.5.1, 0.5.0 and 0.4.x on the other side.
The release APK is signed with the same key as 0.5.1. The Windows installer
is not Authenticode-signed.

### Fixed
- **Stereo CABLE Input is preferred over "CABLE In 16ch".** Automatic output
  picking ranked any "VB-Audio Virtual Cable" device equally, so the 16-channel
  endpoint often won by enumeration order. The engine then had to convert 2
  channels into 16, which blocked the short shared period.
- **IAudioClient3 can keep the advertised minimum period.** Shared-mode init
  first opens the device mix format without `AUTOCONVERTPCM` (that flag is not
  compatible with `InitializeSharedAudioStream`). HRESULT values are logged
  when a period request fails, then the app falls back safely to converted
  PCM and to `IAudioClient`.
- **Jitter-buffer floor and overflow no longer fight the render callback.**
  The target is at least two render periods (20 ms at a 10 ms period, 10 ms
  at a 2.7 ms period). Overflow trims to a high-water mark one period above
  the target instead of dumping back to the bare target. A sample-level drift
  lock skips or inserts one frame per pull instead of dropping whole packets.

### Added
- **Output mode → Auto** (default on new installs) tries the short shared
  period and uses Exclusive only when that would be shorter. An explicit
  Low latency, Stable or Exclusive setting is left unchanged.
- **Optimize VB-CABLE.** The installer runs `CordMic.exe --configure-cable`
  (already elevated) to set stereo CABLE Input and CABLE Output to 16-bit
  48 kHz and to disable enhancements. Settings offers the same action via a
  one-time UAC prompt if the current format differs. `--restore-cable` is
  used by the uninstaller. Design notes: [docs/SECURITY.md](docs/SECURITY.md).
- A one-line hint when Windows keeps a long shared period even though the
  device advertised a shorter one, and when UAC for the helper is declined.

### Changed
- Render device lists are written to the log only when they change.
- The Windows jitter buffer no longer uses packet-drop catch-up in production.

### Catatan rilis (Bahasa Indonesia)
- CABLE Input stereo dipilih daripada "CABLE In 16ch", dan IAudioClient3
  memakai periode minimum perangkat (tanpa `AUTOCONVERTPCM`) bila berhasil.
- Target jitter buffer minimal dua periode render; luapan dipotong ke tanda
  air tinggi, bukan dikosongkan ke target. Koreksi drift memakai satu sampel
  per callback, bukan membuang paket utuh.
- Mode output *Otomatis* (default instal baru) memilih periode stabil
  terpendek. Pilihan eksplisit tidak diganti diam-diam.
- Instalasi mengatur format VB-CABLE stereo 48 kHz dan mematikan enhancement.
  Tombol *Optimalkan VB-CABLE* di Pengaturan meminta UAC sekali bila format
  masih berbeda. `CordMic.exe --restore-cable` mengembalikan nilai semula
  (juga dijalankan saat uninstall). Lihat [docs/SECURITY.md](docs/SECURITY.md).

## [0.5.1] - 2026-11-06

The settings control no longer overlaps the header logo, and the 0.5.0 field-log notes
are written in a neutral maintainer voice. Android `versionCode` is 9. Wire version stays 1;
0.5.1 works with 0.5.0 and 0.4.x on the other side. The release APK is signed with the same
key as 0.5.0, so it installs as an update.

### Fixed
- **Settings overlapped the header logo.** The connect window created the Settings label at
  the default top-left origin and never laid it out against the logo and title, so the two
  drew on top of each other. Settings is now a gear button on the right of the header row
  (Material Icons Round `settings`, with a tooltip and accessible name), in a table layout
  that stays clear of the logo and title at 100%, 125% and 150% DPI.

### Changed
- The 0.5.0 changelog and release notes describe the 0.4.2 field logs in a neutral
  maintainer voice, without referring to a particular machine or quoting a complaint.

### Catatan rilis (Bahasa Indonesia)
- Tombol Pengaturan di jendela desktop menimpa logo CM. Kini berupa tombol roda gigi di
  sisi kanan baris judul, sejajar dengan logo dan nama aplikasi, dan tidak bertumpuk pada
  100%, 125%, dan 150% DPI.
- Catatan rilis 0.5.0 ditulis ulang dalam gaya maintainer yang netral.

## [0.5.0] - 2026-11-06

Lower, steadier PC playback, a louder voice with a noise gate, and a one-page desktop window. Wire version stays 1.
0.4.2 peers still connect: the new flag bits and the 4-byte PING/PONG payload are ignored when they are absent.
Android `versionCode` is 8.

### Root cause (0.4.2 field logs)

Field logs from 0.4.2 on Windows 11 with VB-CABLE in *Low latency* shared mode showed
**period 10.0 ms, buffer 30.0 ms**. Packets are 5 ms. The Normal jitter target is 10 ms
(2 packets) and Low is 5 ms (1 packet). Each WASAPI callback consumes about one period.
A target that is not larger than that pull leaves the buffer empty, so a fraction of a
millisecond of arrival skew underruns the callback. Playback then rebuffers, packets pile
up, and the hard cap dumps them back to the bare target. The same logs show the resulting
oscillation: about 30 underruns/min and about 100 overflows/min on Normal, and about 370
underruns/min and about 1260 overflows/min after switching to Low. The link itself was
clean (loss about 0–0.01%, jitter under 1 ms, round trip about 5–7 ms). Perceived PC delay
of 20–40 ms is mostly the 10 ms period plus a jitter buffer that was averaging about 15 ms
because it kept refilling. Capture levels sat between −36 and −70 dBFS, which is quiet for
a voice stream. One `ping send failed` line was WSAENOBUFS.

### Fixed
- **Jitter target follows the render period.** The effective target is at least one full pull plus one packet. A 10 ms
  period floors Low and Normal at 15 ms (3 packets). Safe (20 ms) is already above that floor.
- **The callback no longer pulls a variable chunk.** Low-latency mode writes at most one period per event and keeps
  about 2 ms already queued, instead of writing `period + 3 ms − padding` (which grew past the target whenever the
  thread woke late).
- **IAudioClient3.** Shared mode asks for the engine's minimum period and falls back to `IAudioClient.Initialize` if
  the device refuses.
- **WSAENOBUFS on the ping socket.** The send backs off from 250 ms to 4 s and logs once per episode, then once when
  it recovers.
- **AAudio details reported HAL capacity.** After shrinking the capture buffer to one burst, the details line now
  shows that actual buffer size rather than the larger capacity the HAL reserved.
- Status text no longer tells you to open a setup-guide wizard (that page is gone). It points at Settings for the
  VB-CABLE download link.
- **Android VoiceChain did not compile.** Kotlin rejects `DoubleArray[i] /= n` when `n` is an `Int` (the inverse FFT
  scale). The phone app and its unit tests were never built in the 0.5.0 PR; the scale is now a plain assignment.

### Added
- **Noise cancellation** (default on), on the phone, before the packet is sent. A 256-point spectral gate. Algorithmic
  delay is **256 samples = 5.33 ms** at 48 kHz. Gain, AGC and the limiter add no samples. Toggle on the phone and in
  the PC settings panel; the PC pushes a change on the next ping (change counter 0 does not override the phone).
- **Mic gain 0 to +24 dB**, default **+12 dB**, plus an AGC that aims at about −14 dBFS using whatever headroom is
  left under the +24 dB cap, and a soft limiter that stays under about −0.5 dBFS. A −40 dBFS sine measures about
  −18 dBFS after the default chain (about +22 dB).
- **Stats line** now appends `period`, `jtarget`, `urate`, `orate`, `nc`, `agc`, `gain`, `phone` and, when the phone
  sends it, `dev`.
- **Desktop window.** One page: a round connect button (disconnected / searching / connected / error) with a short
  colour ease, a status line (phone name or IP, live delay), and a settings panel (output device, output mode,
  latency, noise cancellation, gain). The tray icon and menu stay.
- AAudio tries exclusive low-latency, then shared low-latency, then shared with no performance hint, and sets the
  capture buffer to one burst. Release builds shrink with R8.

### Changed
- NAudio is gone. Device enumeration, notifications and render are CordMic's own WASAPI interop. There is no
  WasapiOut fallback.
- The jitter hot path keeps packets in a fixed ring. After construction, push and pull do not allocate. A 4,000
  packet run allocated under 1 KB, against about 2 MB for the old per-packet arrays.
- Voice chain over 20 s of audio used about 7.4 ms of CPU per 1 s of audio (about 0.7% of one core) in the C# reference.
- A synthetic 3-minute run of the 10 ms-period failure (late wakes, ±0.4 ms arrival jitter) went from about
  **568 underruns/min** with the old target and variable pull to about **2.3/min** with the floored target and a
  fixed one-period pull.

### Catatan rilis (Bahasa Indonesia)
- **Penyebab (log lapangan 0.4.2):** pada Windows 11 dengan VB-CABLE dalam mode shared *Latensi rendah*,
  periode render 10 ms memakan target jitter 10 ms (Normal) atau 5 ms (Rendah), jadi buffer kosong lalu
  dibuang keras. Tautan bersih (kehilangan sekitar 0–0,01%, jitter di bawah 1 ms, round trip sekitar 5–7 ms).
  Level tangkapan −36 sampai −70 dBFS, terlalu pelan untuk aliran suara. Satu peringatan ping adalah WSAENOBUFS.
- Target jitter sekarang minimal satu tarikan render ditambah satu paket (periode 10 ms → lantai 15 ms). Callback
  hanya menulis satu periode. IAudioClient3 meminta periode shared terpendek yang perangkat izinkan.
- Peredam bising (default nyala) menambah **5,3 ms**. Gain mic default **+12 dB** (0…+24) plus AGC dan pembatas.
- Jendela PC satu halaman: satu tombol bulat seperti aplikasi VPN, satu baris status, panel pengaturan (termasuk mode output). Ikon tray tetap.
- Detail AAudio menampilkan ukuran buffer sebenarnya (satu burst), bukan kapasitas HAL. Teks status tidak lagi
  mengarah ke wizard panduan yang sudah dihapus.
- NAudio dihapus. Jalur panas jitter tidak mengalokasi. R8 mengecilkan build rilis Android. Protokol tetap versi 1.

## [0.4.2] - 2026-11-03

Lower and steadier PC-side delay, and an honest breakdown of it. A user measured 25–45 ms PC-side delay with
0.4.1, with the round trip rising from under 10 ms to under 20 ms whenever the delay was around 30 ms or more. This
release fixes the causes found in the receiver code; the effect on real hardware has not been measured yet. No
protocol change: 0.4.2 works with 0.4.x and 0.3.x on the other side.

### Fixed
- **Jitter-buffer backlog could float between the target and 3× the target.** A burst or a slightly fast phone clock
  left extra packets queued until the hard limit (30 ms on Normal) trimmed them. The buffer now checks the smallest
  amount left after each read over ~0.5 s windows and removes a standing excess by playing two consecutive packets
  as one with a 5 ms crossfade. The hard limit remains as a backstop.
- **The Windows output buffer was always full.** NAudio's WasapiOut tops up the whole endpoint buffer on every
  event, so audio waited roughly a full buffer while the tooltip counted a fixed 10 ms. CordMic now has its own
  event-driven WASAPI render loop on an MMCSS "Pro Audio" thread that keeps about one device period plus 3 ms
  queued (*Low latency* mode).
- **Repeated underruns after resuming.** Playback resumed with only the target queued while Windows reads 10 ms at
  a time, so on Low the first read could run dry again. It now waits for enough audio to cover one whole read.
- **RTT pings shared the audio socket and thread on the PC.** PONGs queued behind audio packets in the same receive
  loop. Pings now go out from a separate UDP socket on a random port with its own thread; the phone already replies
  to the sender, so no protocol change is needed. On Android the thread that answers pings now runs at audio
  priority instead of the default priority.

### Added
- Tray menu **Output mode**: *Low latency* (default), *Stable* (whole Windows buffer kept full, the pre-0.4.2
  behaviour) and *Exclusive* (WASAPI exclusive mode; falls back to Low latency with a notice if the device refuses).
  The choice is saved in settings. If CordMic's renderer cannot open the device at all, the old NAudio path is used.
- PC-side delay breakdown in the tooltip and the setup guide: network (½ round trip), jitter buffer (time-averaged
  wait) and Windows output (measured average buffer fill). The log line adds `bufavg`, `bufmin` and `catchup`.
- Garbage collector runs in sustained low-latency mode to avoid blocking collections on the audio threads.
- Tests: catch-up, crossfade, resume sizing, averaged depth and the separate ping socket (C# and Python).

### Changed
- The PC-side delay number is defined differently (see above) and is not directly comparable with 0.4.1. It still
  excludes phone capture, the Windows engine period, VB-CABLE's own buffering and the recording app.
- Python reference receiver: same catch-up and separate ping socket; `__version__` is now 0.4.2 (was 0.3.1).

### What to test
- *Jitter buffer → Low* with *Output mode → Low latency*, then *Exclusive*; compare with a clap test (README,
  Latency). Use *Stable* or *Safe* if audio crackles.
- Set "CABLE Input" and "CABLE Output" to 48000 Hz in Windows Sound settings so Windows does not resample.

### Catatan rilis (Bahasa Indonesia)
- **Antrean jitter buffer bisa naik sampai 3× target.** Kini kelebihan yang menetap dibuang perlahan: dua paket
  berurutan diputar sebagai satu dengan crossfade 5 ms. Batas keras tetap ada.
- **Buffer output Windows selalu penuh.** CordMic kini punya loop render WASAPI sendiri (event, thread MMCSS
  "Pro Audio") yang hanya mengantrekan sekitar satu periode perangkat + 3 ms (mode *Latensi rendah*).
- **Underrun berulang setelah lanjut** diperbaiki: playback menunggu cukup audio untuk satu kali baca penuh.
- **Ping RTT berbagi socket dan thread dengan audio di PC.** Ping kini memakai socket UDP terpisah dengan thread
  sendiri; di Android thread yang membalas ping berjalan dengan prioritas audio. Tidak ada perubahan protokol.
- Menu tray baru **Mode output**: *Latensi rendah* (default), *Stabil* (perilaku lama) dan *Eksklusif*.
- Rincian jeda sisi PC di tooltip dan panduan penyiapan: jaringan, jitter buffer, output Windows. Angkanya
  didefinisikan ulang sehingga tidak bisa dibandingkan langsung dengan 0.4.1; efek di perangkat nyata belum diukur.
- Yang perlu dicoba: *Jitter buffer → Rendah* + *Mode output → Latensi rendah*, lalu *Eksklusif*; atur CABLE
  Input/Output ke 48000 Hz. Pakai *Stabil* atau *Aman* bila suara putus-putus.

## [0.4.1] - 2026-11-03

New CordMic logo across both apps, the installer and the docs. No change to audio, protocol, ports or settings;
0.4.1 works with 0.4.0 and 0.3.x on the other side.

### Changed
- **New logo:** a "CM" monogram with a plug-shaped notch in the M, white on a teal (`#007A7F`) rounded tile. It
  replaces the generic microphone icon on the Android launcher (adaptive icon), the Windows app, installer and tray
  icons, and the README.
- The app accent colour is aligned to the logo teal (`#0B6B5D` → `#007A7F`; dark theme `#5EC6CA`). Contrast stays
  at WCAG AA for text and controls in both themes.
- Small sizes are tuned for legibility: at 16 and 24 px (tray, taskbar, notification) the plug notch is left out
  and the strokes are slightly heavier.
- Tray icons keep their state colours (grey = waiting, teal = streaming, amber = needs attention, red = error) on
  the same rounded tile with the white monogram.

### Added
- The logo in the Android app bar and in the Windows setup guide header; installer header and welcome-page
  bitmaps.
- Android notification icon in the CordMic monogram (white on transparent).
- `docs/assets/`: logo (512 px), transparent marks, a 512 px store icon and a 1280×640 social preview image.
- `tools/brand/make_logo.py`, which regenerates every logo file (PNG, ICO, BMP) from one geometric definition.

### Removed
- `docs/cordmic-icon.png` (replaced by `docs/assets/logo.png`).

### Catatan rilis (Bahasa Indonesia)
- **Logo baru:** monogram "CM" dengan takik berbentuk colokan pada huruf M, putih di atas kotak teal (`#007A7F`).
  Dipakai di ikon peluncur Android, ikon aplikasi, installer dan tray Windows, serta README.
- Warna aksen aplikasi disamakan dengan teal logo (`#007A7F`; tema gelap `#5EC6CA`), kontras tetap memenuhi WCAG AA.
- Pada ukuran 16 dan 24 px takik colokan dihilangkan dan garis sedikit dipertebal agar tetap terbaca.
- Logo tampil di app bar Android, header panduan penyiapan Windows, serta header dan halaman sambutan installer.
- Ikon notifikasi Android memakai monogram CordMic; aset logo dan gambar pratinjau sosial ada di `docs/assets/`.
- Tidak ada perubahan pada audio, protokol, atau pengaturan.

## [0.4.0] - 2026-11-03

"Quiet utility" redesign of the Android and Windows apps. The audio protocol, ports and streaming behaviour are
unchanged; 0.4.0 works with 0.3.x on the other side.

### Changed
- **Android app redesigned** around one status card: a plain-language state (Ready to start, Waiting for USB
  tethering, Looking for your PC, Streaming to your PC, Microphone unavailable), one next step, and one primary
  Start/Stop button. While streaming the card shows a live input level meter, packets sent, send errors and the age
  of the last PC reply.
  - Settings (PC IP, UDP port, microphone mode, AAudio engine) move into a card that collapses with a one-line
    summary once streaming, and is locked while streaming.
  - A collapsible **Details** card shows the capture engine, sample rate, buffer sizes and USB interface.
  - Light theme with a dark theme that follows the system; calm neutral palette with one teal accent, amber and red
    reserved for warnings and errors; Plus Jakarta Sans as the UI font.
  - Accessibility: 48 dp minimum touch targets, AA contrast in both themes, TalkBack labels and live-region
    announcements for state changes, edge-to-edge layout with system-bar insets.
- **Windows app redesigned** in the same language: the setup guide uses a status card with the same state wording,
  a live level meter and real PC-side stats (estimated delay, round trip, loss; shown only while connected), numbered
  steps in a card, and one primary action per step. Plus Jakarta Sans is embedded (falls back to Segoe UI).
- Tray menu is flat and uses the same palette; tray states are now grey (waiting), teal (streaming), amber
  (attention) and red (error), with tooltips in the form "CordMic · <state>".
- Microphone mode names in the Windows app now match the phone app (Voice recognition, Unprocessed,
  Voice communication; Indonesian: Pengenalan suara, Tanpa pemrosesan, Komunikasi suara).

### Added
- New app icon (Material Icons Round `mic` on teal) delivered as standard files: Android mipmap PNGs with an
  adaptive icon, a multi-size Windows `.ico` (16/24/32/48/256 px) for the app, installer and four tray states.
- The Android capture engine exposes its peak level and counters to the UI (read-only; no change to capture or
  sending).
- Robolectric screenshot renders of the Android layouts and design previews of the Windows UI in
  `docs/screenshots/`, plus a Screenshots section in both READMEs.
- `docs/THIRD_PARTY_NOTICES.md` with font, icon and library licenses.

### Notes
- The release APK is signed with the same release key as 0.3.1, so it installs as an update.
- The Windows screenshots in the README are design previews rendered from the app's tokens and strings, not
  captures of the running app.

## [0.3.1] - 2026-11-03

### Added
- English and Indonesian user interface:
  - Windows app follows the Windows display language, with a **Language / Bahasa** tray menu
    (Automatic / English / Bahasa Indonesia).
  - Android app ships `values` (English) and `values-in` (Indonesian) string resources.
  - Installer shows English by default and Indonesian on Indonesian systems.
- Tests that keep the English and Indonesian string tables in sync (.NET and Kotlin).
- MIT license, English README (`README.md`) and Indonesian README (`README.id.md`).

### Changed
- Release APK is signed with the project release key instead of the debug key.
  **If you installed the 0.3.0 APK, uninstall it before installing 0.3.1.**
- Installer publisher and app metadata now read "CordMic contributors".
- Numbers in the tray tooltip are formatted independently of the system locale.

### Fixed
- Android: lint warning about a static Context reference (the streamer now keeps only the application context).

## [0.3.0]

### Changed
- Renamed from UsbMic to CordMic (Android package `dev.cordmic`). The installer removes the old UsbMic
  installation and migrates settings from `%APPDATA%\UsbMic`.

## [0.2.0]

### Added
- Windows tray app with setup guide, NSIS installer, firewall rule and phone-adapter metric task.
- Android binds UDP 50005 on the tethering interface so the PC can contact the phone directly.

## [0.1.0]

### Added
- Android capture app (AAudio, foreground service) and Python reference receiver.
