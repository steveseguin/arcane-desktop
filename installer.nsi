Unicode True
ManifestSupportedOS all
RequestExecutionLevel user
!include MUI2.nsh
!include x64.nsh

Name "Arcane Desktop"
!ifdef SMOKE
  !define KEY "Software\ArcaneDesktopSetupSmoke"
  !define LINK "$INSTDIR\Arcane Desktop.lnk"
  InstallDir "${__FILEDIR__}\build\test install"
  OutFile "build\test-setup.exe"
!else
  !define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneDesktop"
  !define LINK "$SMPROGRAMS\Arcane Desktop.lnk"
  InstallDir "$LOCALAPPDATA\Programs\Arcane Desktop"
  !ifdef BUNDLE
    OutFile "build\Arcane-Setup-x64-${VERSION}.exe"
  !else
    OutFile "build\ArcaneDesktop-Setup-x64-${VERSION}.exe"
  !endif
!endif

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "FileDescription" "Arcane Desktop Setup"
VIAddVersionKey /LANG=1033 "ProductName" "Arcane Desktop"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright 2026 Steve Seguin"
SetCompressor /SOLID lzma
AllowSkipFiles off
!define MUI_ICON "build\Arcane.ico"
!define MUI_UNICON "build\Arcane.ico"
!define MUI_ABORTWARNING
!ifdef BUNDLE
!include engine-page.nsh
Page custom EnginePage EngineSelection
!else
!define MUI_WELCOMEPAGE_TITLE "Install Arcane Desktop"
!define MUI_WELCOMEPAGE_TEXT "Install the chat app for your Windows account in $INSTDIR.$\r$\n$\r$\nUse a local Arcane engine and GGUF model or connect to an existing Arcane server. This installer includes the desktop app only.$\r$\n$\r$\nClose Arcane Desktop before upgrading."
!insertmacro MUI_PAGE_WELCOME
!endif
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\ArcaneDesktop.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "Arcane Desktop requires x64 Windows." /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext current
  !ifdef BUNDLE
    Call ChooseEngine
  !endif
FunctionEnd

Section "Arcane Desktop"
  ; A running copy, read-only file or missing write permission can block an upgrade.
  check_access:
  IfFileExists "$INSTDIR\ArcaneDesktop.exe" 0 ready
  ClearErrors
  FileOpen $0 "$INSTDIR\ArcaneDesktop.exe" a
  IfErrors 0 unlocked
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Setup can't update this file.$\r$\n$INSTDIR\ArcaneDesktop.exe$\r$\n$\r$\nIf Arcane Desktop is running, exit it from the notification area. Check that the file isn't read-only and you have permission to change it, then choose Retry." /SD IDCANCEL IDRETRY check_access
  Abort "Setup couldn't write to $INSTDIR\ArcaneDesktop.exe"
  unlocked:
  FileClose $0
  ready:
  !ifdef BUNDLE
    Call InstallEngine
  !endif
  SetOutPath "$INSTDIR"
  File "build\ArcaneDesktop.exe"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "${LINK}" "$INSTDIR\ArcaneDesktop.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "Arcane Desktop"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\ArcaneDesktop.exe"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetRegView 64
  SetShellVarContext current
  Delete "$INSTDIR\ArcaneDesktop.exe"
  IfFileExists "$INSTDIR\ArcaneDesktop.exe" 0 +3
    MessageBox MB_OK|MB_ICONSTOP "Close Arcane Desktop before uninstalling." /SD IDOK
    Abort
  Delete "${LINK}"
  !ifndef SMOKE
    ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "ArcaneDesktop"
    ${If} $0 == '"$INSTDIR\ArcaneDesktop.exe" --tray'
      DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "ArcaneDesktop"
    ${EndIf}
  !endif
  Delete "$INSTDIR\Uninstall.exe"
  DeleteRegKey HKCU "${KEY}"
  RMDir "$INSTDIR"
SectionEnd
