; CordMic installer (NSIS 3, Unicode). Build:  makensis -V2 -DVERSION=x.y.z [-DVERSION_NUMERIC=x.y.z] cordmic.nsi
; Input: ../publish (dotnet publish win-x64 single-file) and tools/*.ps1

Unicode true
SetCompressor /SOLID lzma
SetCompressorDictSize 64

!define APPNAME   "CordMic"
!ifndef VERSION
  !define VERSION "0.5.5"
!endif
; VIProductVersion must be four numeric parts. Pre-release labels (0.8.0-beta.1) stay in VERSION / DisplayVersion.
!ifndef VERSION_NUMERIC
  !define VERSION_NUMERIC "0.5.5"
!endif
!define PUBLISHER "CordMic contributors"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\CordMic"
!define RUNKEY    "Software\Microsoft\Windows\CurrentVersion\Run"
; Pre-0.3.0 product name (upgrade path: the old install is removed cleanly, user settings are kept).
!define LEGACYNAME "UsbMic"
!define LEGACYKEY  "Software\Microsoft\Windows\CurrentVersion\Uninstall\UsbMic"
!define PS        "$WINDIR\sysnative\WindowsPowerShell\v1.0\powershell.exe"

Name "${APPNAME} ${VERSION}"
OutFile "..\..\dist\CordMic-Setup-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\CordMic"
InstallDirRegKey HKLM "${UNINSTKEY}" "InstallLocation"
RequestExecutionLevel admin
BrandingText "CordMic ${VERSION}"
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${VERSION_NUMERIC}.0"
VIAddVersionKey /LANG=0 "ProductName" "CordMic"
VIAddVersionKey /LANG=0 "FileDescription" "CordMic Setup"
VIAddVersionKey /LANG=0 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=0 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=0 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=0 "LegalCopyright" "Copyright (c) ${PUBLISHER}. MIT License."

!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!define MUI_ICON   "..\src\CordMic.App\Assets\cordmic.ico"
!define MUI_UNICON "..\src\CordMic.App\Assets\cordmic.ico"
!define MUI_ABORTWARNING
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "art\header.bmp"
!define MUI_HEADERIMAGE_UNBITMAP "art\header.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP "art\welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "art\welcome.bmp"
!define MUI_COMPONENTSPAGE_NODESC

!define MUI_WELCOMEPAGE_TITLE "$(TxtWelcomeTitle)"
!define MUI_WELCOMEPAGE_TEXT "$(TxtWelcomeText)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "$(TxtFinishTitle)"
!define MUI_FINISHPAGE_TEXT "$(TxtFinishText)"
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "$(TxtFinishRun)"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchUnelevated
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; English is the default; Indonesian is picked automatically when the Windows UI language is Indonesian.
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Indonesian"

LangString TxtWelcomeTitle ${LANG_ENGLISH} "Install CordMic"
LangString TxtWelcomeTitle ${LANG_INDONESIAN} "Pasang CordMic"
LangString TxtWelcomeText ${LANG_ENGLISH} "CordMic turns an Android phone into a PC microphone over a USB cable (USB tethering), with no Wi-Fi and no USB debugging.$\r$\n$\r$\nThis installer will:$\r$\n  • install the CordMic tray app$\r$\n  • open UDP port 50005 in the firewall (USB tethering link only, Private profile)$\r$\n  • give the phone adapter a low priority so games keep using LAN/Wi-Fi$\r$\n$\r$\nAn optional step can download VB-CABLE from its official site (verified, not bundled). A reboot may be required afterward."
LangString TxtWelcomeText ${LANG_INDONESIAN} "CordMic menjadikan HP Android sebagai mikrofon PC lewat kabel USB (USB tethering), tanpa Wi-Fi dan tanpa USB debugging.$\r$\n$\r$\nInstaller ini akan:$\r$\n  • memasang aplikasi tray CordMic$\r$\n  • membuka port UDP 50005 di firewall (hanya link USB tethering, profil Private)$\r$\n  • membuat adapter HP berprioritas rendah agar game tetap pakai LAN/Wi-Fi$\r$\n$\r$\nLangkah opsional dapat mengunduh VB-CABLE dari situs resminya (diverifikasi, tidak dibundle). Restart mungkin diperlukan setelahnya."
LangString TxtFinishTitle ${LANG_ENGLISH} "CordMic is installed"
LangString TxtFinishTitle ${LANG_INDONESIAN} "CordMic sudah terpasang"
LangString TxtFinishText ${LANG_ENGLISH} "CordMic runs in the system tray (bottom right). The setup guide opens when the app starts."
LangString TxtFinishText ${LANG_INDONESIAN} "CordMic berjalan di tray (pojok kanan bawah). Panduan penyiapan akan terbuka saat aplikasi dijalankan."
LangString TxtFinishRun ${LANG_ENGLISH} "Run CordMic now"
LangString TxtFinishRun ${LANG_INDONESIAN} "Jalankan CordMic sekarang"
LangString TxtNeed64 ${LANG_ENGLISH} "CordMic requires 64-bit Windows."
LangString TxtNeed64 ${LANG_INDONESIAN} "CordMic membutuhkan Windows 64-bit."
LangString TxtRemoveLegacy ${LANG_ENGLISH} "Removing the old ${LEGACYNAME} installation…"
LangString TxtRemoveLegacy ${LANG_INDONESIAN} "Menghapus instalasi lama ${LEGACYNAME}…"
LangString TxtClosing ${LANG_ENGLISH} "Closing running CordMic…"
LangString TxtClosing ${LANG_INDONESIAN} "Menutup CordMic yang sedang berjalan…"
LangString TxtShortcutDesc ${LANG_ENGLISH} "Use your phone as a PC microphone over USB"
LangString TxtShortcutDesc ${LANG_INDONESIAN} "HP sebagai mikrofon PC lewat USB"
LangString TxtConfigure ${LANG_ENGLISH} "Configuring the firewall (UDP 50005) and phone adapter priority…"
LangString TxtConfigure ${LANG_INDONESIAN} "Mengatur firewall (UDP 50005) dan prioritas adapter HP…"
LangString TxtPsFailed ${LANG_ENGLISH} "PowerShell setup failed ($0). Using netsh for the firewall."
LangString TxtPsFailed ${LANG_INDONESIAN} "PowerShell setup gagal ($0). Memakai netsh untuk firewall."
LangString SecMainName ${LANG_ENGLISH} "CordMic (required)"
LangString SecMainName ${LANG_INDONESIAN} "CordMic (wajib)"
LangString SecStartupName ${LANG_ENGLISH} "Start automatically with Windows"
LangString SecStartupName ${LANG_INDONESIAN} "Jalan otomatis saat Windows mulai"
LangString SecDesktopName ${LANG_ENGLISH} "Desktop shortcut"
LangString SecDesktopName ${LANG_INDONESIAN} "Shortcut di Desktop"
LangString SecCableName ${LANG_ENGLISH} "Download and install VB-CABLE (official)"
LangString SecCableName ${LANG_INDONESIAN} "Unduh dan pasang VB-CABLE (resmi)"
LangString TxtCableFail ${LANG_ENGLISH} "Could not download or verify VB-CABLE. The official page will open so you can install it yourself."
LangString TxtCableFail ${LANG_INDONESIAN} "Tidak bisa mengunduh atau memverifikasi VB-CABLE. Halaman resmi akan dibuka supaya kamu bisa memasangnya sendiri."
LangString TxtCableReboot ${LANG_ENGLISH} "VB-CABLE setup finished. A reboot may be required before the virtual microphone appears."
LangString TxtCableReboot ${LANG_INDONESIAN} "Setup VB-CABLE selesai. Komputer mungkin perlu di-restart sebelum mikrofon virtual muncul."

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "$(TxtNeed64)"
    Abort
  ${EndIf}
  SetRegView 64
  Call AdjustCableSection
FunctionEnd

Function un.onInit
  SetRegView 64
FunctionEnd

; Audit follow-up: the installer locks down the install folder (administrators write, users read). To never apply that
; to a folder that holds other things (a typed path such as C:\Users\name), the folder must be named CordMic; the
; Browse button already appends \CordMic.
Function .onVerifyInstDir
  ${GetFileName} "$INSTDIR" $R0
  ${If} $R0 != "CordMic"
    Abort
  ${EndIf}
FunctionEnd

; Administrators and SYSTEM may write, Users may read and run. Explicit and inherited entries are removed first, so a
; folder that a standard user created beforehand (e.g. C:\CordMic, where C:\ lets users create folders) cannot keep
; its write access. Runs before any file is extracted, so nothing elevated is ever read from a user-writable folder.
Function HardenInstallDir
  ${GetFileName} "$INSTDIR" $R0
  ${If} $R0 != "CordMic"
    DetailPrint "Install folder is not named CordMic; folder permissions left unchanged."
    Return
  ${EndIf}
  CreateDirectory "$INSTDIR"
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$INSTDIR" /reset /C /Q'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$INSTDIR" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX /C /Q'
  Pop $0
  ${If} $0 != 0
    DetailPrint "Could not restrict the install folder permissions (icacls exit $0)."
  ${EndIf}
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$INSTDIR" /setowner *S-1-5-32-544 /T /C /Q'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$INSTDIR\*" /reset /T /C /Q'
  Pop $0
FunctionEnd

; Start the tray app as the logged-in user (not elevated): explorer.exe launches it with the shell's token.
Function LaunchUnelevated
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\CordMic.exe"'
FunctionEnd

; 0.6.1 (audit L10): a silent update that fails still brings the (previous) tray app back, so the mic does not stay down.
Function .onInstFailed
  ${If} ${Silent}
  ${AndIf} ${FileExists} "$INSTDIR\CordMic.exe"
    Call LaunchUnelevated
  ${EndIf}
FunctionEnd

;  Upgrade from the old brand: stop the old exe, remove its firewall rule, scheduled task, autostart value,
;  shortcuts, program files and uninstall entry. %APPDATA%\${LEGACYNAME}\settings.json is NOT deleted:
;  CordMic copies it to %APPDATA%\CordMic on first start.
Function RemoveLegacyUsbMic
  ReadRegStr $1 HKLM "${LEGACYKEY}" "InstallLocation"
  ${If} $1 == ""
  ${AndIf} ${FileExists} "$PROGRAMFILES64\${LEGACYNAME}\${LEGACYNAME}.exe"
    StrCpy $1 "$PROGRAMFILES64\${LEGACYNAME}"
  ${EndIf}
  ReadRegStr $2 HKCU "${RUNKEY}" "${LEGACYNAME}"
  ${If} $1 == ""
  ${AndIf} $2 == ""
    Return
  ${EndIf}
  DetailPrint "$(TxtRemoveLegacy)"
  nsExec::Exec '"$SYSDIR\taskkill.exe" /IM ${LEGACYNAME}.exe /F'
  Pop $0
  Sleep 700
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="${LEGACYNAME} (UDP 50005)"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\schtasks.exe" /Delete /TN "\${LEGACYNAME}\SetTetherMetric" /F'
  Pop $0
  DeleteRegValue HKCU "${RUNKEY}" "${LEGACYNAME}"
  SetShellVarContext all
  Delete "$SMPROGRAMS\${LEGACYNAME}.lnk"
  ReadEnvStr $3 "PROGRAMDATA"
  ${If} $3 != ""
    RMDir /r "$3\${LEGACYNAME}"  ; machine-wide setup/metric logs only (user settings live in %APPDATA%)
  ${EndIf}
  SetShellVarContext current
  Delete "$DESKTOP\${LEGACYNAME}.lnk"
  ${If} $1 != ""
  ${AndIf} $1 != "$INSTDIR"
    RMDir /r "$1\tools"
    Delete "$1\${LEGACYNAME}.exe"
    Delete "$1\Uninstall.exe"
    Delete "$1\*.dll"
    RMDir "$1"
  ${EndIf}
  DeleteRegKey HKLM "${LEGACYKEY}"
FunctionEnd

Section "$(SecMainName)" SecMain
  SectionIn RO
  DetailPrint "$(TxtClosing)"
  ; 0.6.2+: ask a running CordMic to quit cleanly (saves settings, flushes its log); older versions ignore this.
  System::Call 'kernel32::OpenEventW(i 0x0002, i 0, w "Local\CordMic.Quit") p .r1'
  ${If} $1 <> 0
    System::Call 'kernel32::SetEvent(p r1)'
    System::Call 'kernel32::CloseHandle(p r1)'
    Sleep 1500
  ${EndIf}
  nsExec::Exec '"$SYSDIR\taskkill.exe" /IM CordMic.exe /F'
  Pop $0
  Sleep 700

  Call RemoveLegacyUsbMic

  Call HardenInstallDir
  SetOutPath "$INSTDIR"
  File /r /x "*.pdb" "..\publish\*.*"
  SetOutPath "$INSTDIR\tools"
  File "tools\set-tether-metric.ps1"
  File "tools\cordmic-setup.ps1"
  File "tools\install-vbcable.ps1"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\CordMic.lnk" "$INSTDIR\CordMic.exe" "" "$INSTDIR\CordMic.exe" 0 SW_SHOWNORMAL "" "$(TxtShortcutDesc)"

  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayName" "CordMic"
  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr   HKLM "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\CordMic.exe"
  WriteRegStr   HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr   HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "EstimatedSize" 150000

  DetailPrint "$(TxtConfigure)"
  nsExec::ExecToLog '"${PS}" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$INSTDIR\tools\cordmic-setup.ps1" -Action Install -InstallDir "$INSTDIR\tools"'
  Pop $0
  ${If} $0 != 0
    DetailPrint "$(TxtPsFailed)"
    ; Fallback rule admits loopback only (audit follow-up: never the whole local subnet). The phone link is opened
    ; by the SYSTEM task once PowerShell setup succeeds (re-run the installer or the tray repair).
    nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall add rule name="CordMic (UDP 50005)" dir=in action=allow protocol=UDP localport=50005 program="$INSTDIR\CordMic.exe" remoteip=127.0.0.1 profile=private'
    Pop $0
  ${EndIf}

  DetailPrint "Optimizing VB-CABLE (48 kHz stereo, enhancements off) if it is installed..."
  nsExec::ExecToLog '"$INSTDIR\CordMic.exe" --configure-cable'
  Pop $0
  ${If} $0 != 0
  ${AndIf} $0 != 2
    DetailPrint "VB-CABLE optimize skipped or failed (exit $0). CordMic will still work."
  ${EndIf}

  ${If} ${Silent}
    Call LaunchUnelevated
  ${EndIf}
SectionEnd

Section "$(SecCableName)" SecCable
  DetailPrint "Downloading the official VB-CABLE package (VB-Audio donationware)..."
  nsExec::ExecToLog '"${PS}" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$INSTDIR\tools\install-vbcable.ps1"'
  Pop $0
  ${If} $0 != 0
    DetailPrint "VB-CABLE download/verify failed (exit $0)."
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(TxtCableFail)"
    ExecShell "open" "https://vb-audio.com/Cable/"
  ${Else}
    DetailPrint "$(TxtCableReboot)"
  ${EndIf}
SectionEnd

Function AdjustCableSection
  ; Default-checked when no CABLE device is present; uncheck if it already looks installed.
  IfFileExists "$SYSDIR\drivers\vbaudio_cable64_win10.sys" 0 +2
    SectionSetFlags ${SecCable} 0
FunctionEnd

Section "$(SecStartupName)" SecStartup
  WriteRegStr HKCU "${RUNKEY}" "CordMic" '"$INSTDIR\CordMic.exe" --tray'
SectionEnd

Section /o "$(SecDesktopName)" SecDesktop
  SetShellVarContext current
  CreateShortcut "$DESKTOP\CordMic.lnk" "$INSTDIR\CordMic.exe"
SectionEnd

Section "Uninstall"
  nsExec::Exec '"$SYSDIR\taskkill.exe" /IM CordMic.exe /F'
  Pop $0
  Sleep 700
  DetailPrint "Restoring VB-CABLE device format if CordMic changed it..."
  nsExec::ExecToLog '"$INSTDIR\CordMic.exe" --restore-cable'
  Pop $0
  nsExec::ExecToLog '"${PS}" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$INSTDIR\tools\cordmic-setup.ps1" -Action Uninstall'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="CordMic (UDP 50005)"'
  Pop $0

  DeleteRegValue HKCU "${RUNKEY}" "CordMic"
  DeleteRegKey HKLM "${UNINSTKEY}"
  SetShellVarContext all
  Delete "$SMPROGRAMS\CordMic.lnk"
  SetShellVarContext current
  Delete "$DESKTOP\CordMic.lnk"

  RMDir /r "$INSTDIR\tools"
  Delete "$INSTDIR\*.exe"
  Delete "$INSTDIR\*.dll"
  RMDir "$INSTDIR"
  ; Settings (%APPDATA%\CordMic) and logs (%LOCALAPPDATA%\CordMic) are kept on purpose.
SectionEnd
