# Security notes

CordMic is a local USB-tethering audio app. This page describes the privileged
helper introduced in 0.5.2 and how to undo what it changes, and the network
access the apps perform (current as of the unreleased protocol 2 changes).

## What the app changes

The everyday tray app (`CordMic.exe`) runs **as the signed-in user**
(`asInvoker`). It does not require administrator rights and does not write to
`HKLM`.

Setting a Windows audio endpoint's default format (`PKEY_AudioEngine_DeviceFormat`
/ `PKEY_AudioEngine_OEMFormat`) and turning off audio enhancements
(`PKEY_AudioEndpoint_Disable_SysFx`) needs administrator access to that
endpoint's property store under
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices`. CordMic never
elevates the tray app for this. Instead a **fixed-verb helper mode of the same
executable** does it once:

- The installer (already elevated) runs `CordMic.exe --configure-cable` after
  copying files, so a normal install applies the VB-CABLE settings without an
  extra prompt.
- Settings has an **Optimize VB-CABLE** button. It starts the same executable
  with `Verb=runas` and the argument `--configure-cable` only when the current
  format is not already 16- or 24-bit PCM, 48 kHz, 2 channels (or enhancements
  are still on). If User Account Control is declined, CordMic keeps running and
  shows a one-line hint.

`--restore-cable` writes the backed-up values back. The uninstaller runs it
before deleting `CordMic.exe`. You can also run it by hand (a UAC prompt
appears if you are not already elevated):

```
CordMic.exe --restore-cable
```

The helper changes **only** the stereo endpoints whose friendly name is
`CABLE Input (VB-Audio Virtual Cable)` or `CABLE Output (VB-Audio Virtual Cable)`
**and** whose manufacturer or name identifies VB-Audio. Multi-channel endpoints
such as `CABLE In 16ch` are never written. Device ids are taken from MMDevice
enumeration and must match
`{0.0.0.00000000}.{guid}` (render) or `{0.0.1.00000000}.{guid}` (capture). The
command line cannot supply a path, a device id, or any other argument.

Writes go through `IPropertyStore` (`STGM_READWRITE`) on those endpoints. If
that fails, the helper falls back to the same endpoint's `Properties` registry
key, built from the enumerated id — never from input. No other registry keys
are opened for writing. Exclusive-mode checkboxes are left at the VB-CABLE
default (normally allowed); CordMic tries WASAPI exclusive at runtime and
falls back if the device refuses.

Previous values are stored in `%ProgramData%\CordMic\cable-format-backup.json`
with an ACL that grants full control to Administrators and SYSTEM and read
access to Users. The first successful configure keeps that backup so later
runs cannot overwrite the original with the optimized format. Helper actions
are logged to `%ProgramData%\CordMic\cable-helper.log`.

From 0.6.1 the elevated helper uses `%ProgramData%\CordMic` only if it is a
real folder (not a junction or symbolic link) owned by Administrators; the
installer sets that owner and ACL. A backup or log in a folder that fails the
check is not read or written, and the backup is created with `CreateNew`, so a
pre-planted file is never followed or overwritten.

## What the helper refuses

- Any argument other than exactly `--configure-cable` or `--restore-cable`
  (exit code 1). Extra tokens, paths and device ids are rejected.
- Writing a property whose key is not in the compiled allow-list
  (`DeviceFormat`, `OEMFormat`, `Disable_SysFx`).
- Restoring onto an endpoint that is no longer a live stereo VB-CABLE target,
  or from a backup that fails validation (bad JSON, wrong version, illegal
  key, malformed blob).
- Network access, launching `cmd.exe` / PowerShell, or downloading anything.

Exit codes: `0` success (including "already configured" and "nothing to
restore"), `1` usage, `2` no matching VB-CABLE endpoints (the installer treats
this as fine), `3` I/O or backup failure with no changes, `4` partial write.

## Which phones the PC accepts

- **Sources.** The receiver handles packets only from `127.0.0.1` and from the
  tethering adapter's subnet, and only when the packet arrived on that adapter
  (the arrival interface is read from `IP_PKTINFO`). A sender on Wi-Fi, LAN or
  VPN is dropped without a reply even if it uses an address from the tethering
  range, and the status line says so if such packets keep arriving.
- **Which adapters count as the phone.** An adapter is classified by the USB
  vendor id in its Plug and Play id:
  - *Phone*: a known phone maker or phone chipset vendor (Google, Samsung,
    Xiaomi, OPPO/OnePlus/realme, vivo, Huawei/Honor, Motorola, LG, Sony, ASUS,
    Nothing, HTC, ZTE, MediaTek, Qualcomm, Unisoc and others; the list is in
    `PhoneAdapterRules.cs` and `set-tether-metric.ps1`, which a test keeps
    equal). An administrator can add vendor ids, one per line, in
    `%ProgramData%\CordMic\phone-usb-vids.txt`.
  - *Not a phone*: USB network chips, docks and gadget ids (Realtek, ASIX,
    Microchip/SMSC, Apple, Lenovo, Dell, HP, Microsoft, Intel, Linux gadget and
    others), and any adapter that is not on USB. These are ignored.
  - *Unverified*: any other USB vendor. CordMic trusts only the phone's own
    address (the adapter's gateway, as a /32) on that interface, and does not
    change its routes, DNS or network category.
- **One phone.** The first phone that streams becomes the peer. The lock is
  keyed by address **and port**, so a second process on the same phone cannot
  inject audio or end the session. Until the peer stops for 3 s or says
  goodbye, audio, PONG and BYE from any other endpoint are ignored.
- **Firewall.** The rule *CordMic (UDP 50005)* is created for the *Private*
  profile and `127.0.0.1`. The SYSTEM task `\CordMic\SetTetherMetric` narrows
  it to the phone adapters' subnets (or the phone's /32 for an unverified
  adapter) and binds it to those adapters with `-InterfaceAlias` whenever the
  network changes, and on install or upgrade. When the PowerShell firewall
  cmdlets are unavailable, the installer's `netsh` fallback rule admits
  `127.0.0.1` only; it never opens the whole local subnet.
- **Optional pairing code.** *Require a pairing code on the phone* (main window,
  off by default) shows a 10-character code such as `K7Q2M-9XPRT` (Crockford
  Base32, 50 bits; case, spaces and dashes are ignored, and O/I/L are read as
  0/1/1). The phone enters it once under Settings. The handshake:
  1. The PC sends a random 16-byte challenge `Nc`.
  2. The phone answers `Nc ‖ Np ‖ HMAC(K, "phone proof" ‖ Nc ‖ Np)` with its own
     random `Np`, where `K = PBKDF2-SHA256(code, 200 000 iterations)`.
  3. The PC answers `Np ‖ HMAC(K, "pc confirm" ‖ Nc ‖ Np)`, so the phone knows it
     reached a PC that holds the same code.
  4. Both sides derive one key per direction from `K`, `Nc` and `Np`. Every
     later packet in both directions (audio, HELLO, PING, PONG, BYE) carries a
     16-byte tag, the first 16 bytes of HMAC-SHA256 over the datagram. Packets
     with a missing or wrong tag are dropped; audio more than 512 packets older
     than the newest one and PINGs or PONGs that do not advance the sequence
     number are dropped as replays.

  The code never travels. Five wrong answers pause pairing from that address
  for 60 s, and more than 20 wrong answers in 60 s from all addresses pause it
  for everyone. With the option off, a phone on the tethering cable connects
  without a code, as before. A phone that has a code set streams only to a PC
  that completes the handshake, and shows a hint when the PC has pairing off.

  *Strength.* Someone who records one handshake can test guesses offline. With
  50 bits and 200 000 iterations an exhaustive search costs about 2 × 10^20
  HMAC-SHA256 operations: on the order of 10^5 years on an 8-core desktop CPU
  (about 250 guesses per second) and centuries on a current GPU. The 6-digit
  code used up to 1.1.1 (20 000 iterations) could be recovered from one
  recorded exchange in minutes; it should not be described as slow to guess.

  *Why not a PAKE.* A password-authenticated key exchange (CPace, SPAKE2)
  would remove offline guessing entirely, but needs elliptic-curve point
  arithmetic that neither Android at API 29 nor .NET 8 exposes, so it would mean
  shipping a hand-written curve implementation on both sides. A longer code
  with a slow KDF gives a large margin for a cable-attached link and keeps both
  implementations on platform crypto (`PBKDF2WithHmacSHA256` / `HmacSHA256` on
  Android, `Rfc2898DeriveBytes` / `HMACSHA256` on Windows).

  *Per-packet cost.* The tag adds 16 bytes to a 500-byte audio packet (about
  3 %) and one HMAC-SHA256 per packet; signing measures under 1 µs per packet on
  a desktop JVM and stays in the low microseconds on phone CPUs, against a 5 ms
  packet interval. Neither side allocates per packet.
- **Protocol version.** Pairing v2 and the tags need protocol version 2 (the
  header's version byte). Version 1 packets (CordMic 1.1.1 or older) are not
  accepted. The PC shows *Update CordMic on the phone* and the phone shows a
  matching hint, instead of failing silently. Phone and PC must be updated
  together.
- **Phone side.** The phone accepts control packets only from its PC:
  - With a manual PC address, only that address.
  - On USB tethering, only addresses on the tethering subnet other than the
    phone's own, and once it streams to a PC, only that PC. A HELLO from any
    other host can no longer move the stream.
  - On Wi-Fi without a manual address, no HELLO is followed.
  - With a pairing code set, every HELLO and PING must carry a valid tag.

  The phone's socket no longer sets `SO_REUSEADDR`.
- **USB accessory start.** `AccessoryActivity` is exported because Android
  delivers `USB_ACCESSORY_ATTACHED` to it. It starts the microphone only for
  that system action, for an accessory that identifies as CordMic, that is
  currently attached, and for which the app already holds USB permission.
  `MicService` repeats the check before it starts capture.
- **Update status receiver.** The receiver for package-installer status is
  registered as not exported on every Android version. Up to 1.1.1 the flag
  was applied only on Android 13+, so on Android 10–12 another app could send
  it a forged status carrying an Intent to start. On 10–12 the receiver is now
  guarded by a signature-level permission that only CordMic holds (androidx
  `ContextCompat.RECEIVER_NOT_EXPORTED`). In addition, a confirmation Intent
  that resolves to a non-system app is not started.

## Installer and the SYSTEM task

- The install folder must be named `CordMic`. The installer resets its ACL to
  Administrators and SYSTEM (full control) and Users (read and execute), with
  inheritance from the parent removed, before copying files, so a folder the
  user created beforehand cannot keep extra write access.
- The scheduled task `\CordMic\SetTetherMetric` runs as SYSTEM. It runs a copy
  of `set-tether-metric.ps1` in `%ProgramData%\CordMic\bin`, which is recreated
  on every install with the same administrator-only ACL. It never runs a script
  from the user-chosen install folder. The copy in `tools\` remains for manual
  use.

## Downloaded installers (0.6.1)

The update installer and the VB-CABLE setup are downloaded into memory, checked
(SHA-256, and for VB-CABLE the Authenticode signature and signer), and written
to a new folder with a random name whose ACL allows only the current user,
SYSTEM and Administrators. Each file stays open with write and delete sharing
denied from the hash check until the started process has opened it, so the
file cannot be replaced between the check and the launch.

## Network access

Audio, discovery and control traffic stay on the USB tethering link (UDP 50005,
tethering subnet only). Apart from that, CordMic makes only these requests, all over
HTTPS and without an account:

- **Update check** (phone and PC, from 0.5.5): the latest GitHub Release of
  `Lukecinate/cordmic`, when *Check for updates* is used or, if *Auto update* is
  on, at launch and about every six hours. A downloaded asset is installed only
  if its SHA-256 matches the release's `SHA256SUMS` and its version is newer.
  Android additionally requires the APK signing certificate to match the
  installed app.
- **VB-CABLE download** (installer task and Settings button, from 0.5.5):
  VB-Audio's official `VBCABLE_Driver_Pack46.zip` from `download.vb-audio.com`,
  checked against a pinned SHA-256 (and the Authenticode signer where possible)
  before VB-Audio's own setup is started. VB-CABLE binaries are never
  redistributed by CordMic.

There is no telemetry or analytics. The phone's device probe runs locally; only
a short capability summary and the model name are sent to the PC over the
tethering link. From 0.5.7 the phone also reports four voice-chain levels (noise
floor, gate state, Auto volume gain, pause expander gain) to the connected PC
when the PC asks for them; they are written only to the local PC log. From 0.6.0
three more flags travel the same way (capture silenced by another app, Studio
bypass active, device noise suppression suspected). The phone reads Android's
recording configurations only for its own capture. PC Studio noise reduction
runs locally (`rnnoise.dll`) and sends nothing. No audio
or level data is sent anywhere else. The elevated `--configure-cable` / `--restore-cable` helper
performs no network access.

## How to undo

1. Uninstall CordMic (the installer runs `--restore-cable`), or
2. Run `CordMic.exe --restore-cable` from an elevated command prompt, or
3. In Windows Settings → Sound, open **CABLE Input** (the stereo device, not
   16ch) and **CABLE Output** → Properties → Advanced, and pick the format you
   want. Enhancements can be turned back on there as well.

The backup file is not deleted on uninstall so you can inspect what was saved.

## Reporting issues

Please open a GitHub issue at https://github.com/Lukecinate/cordmic/issues
with the relevant lines from `cable-helper.log` (no secrets are written there).
