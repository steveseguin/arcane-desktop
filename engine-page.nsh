; Keep the lab's engine installers intact. They own PATH, update preferences,
; target checks, runtime licenses, and their separate uninstall registration.
!include nsDialogs.nsh
!include FileFunc.nsh
!define ENGINEKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneEngine"
Var Edition
Var Existing
Var Advice
Var LpgOption
Var B70Option
Var DesktopOption

Function ChooseEngine
  ReadRegStr $Existing HKCU "${ENGINEKEY}" "Target"
  StrCpy $Edition "desktop"
  ${If} ${Silent}
    ${GetParameters} $0
    ClearErrors
    ${GetOptions} $0 "/ENGINE=" $1
    ${Unless} ${Errors}
      StrCpy $Edition $1
    ${EndUnless}
    Return
  ${EndIf}
  InitPluginsDir
  File /oname=$PLUGINSDIR\DetectGpu.exe "build\DetectGpu.exe"
  ExecWait '"$PLUGINSDIR\DetectGpu.exe"' $0
  StrCpy $Advice "No Intel GPU detected. Use Desktop with a server or check the Intel driver."
  ${If} $0 == 1
    StrCpy $Edition "xe-lpg"
    StrCpy $Advice "Intel integrated graphics detected (8086:7D67). Try Xe-LPG for local text chat."
  ${ElseIf} $0 == 2
    StrCpy $Edition "b70"
    StrCpy $Advice "Intel Arc Pro B70 detected. Windows inference on B70 still needs testing."
  ${ElseIf} $0 == 3
    StrCpy $Advice "Untested Intel graphics detected. You can try Xe-LPG for local text chat."
  ${ElseIf} $0 == 4
    StrCpy $Advice "Several Intel GPUs detected. Choose the target and set the GPU index in Desktop."
  ${EndIf}
  ${If} $Existing != ""
    StrCpy $Edition "desktop"
    StrCpy $Advice "Keeping the installed $Existing engine. Select it below to reinstall version 0.1.0."
  ${EndIf}
FunctionEnd

Function EnginePage
  !insertmacro MUI_HEADER_TEXT "Install Arcane Desktop" "Windows x64 preview for this account. Close Arcane before upgrading."
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 1u 100% 24u "$Advice"
  Pop $0
  ${NSD_CreateRadioButton} 0 31u 100% 14u "Desktop + Xe-LPG engine 0.1.0 (experimental text chat)"
  Pop $LpgOption
  ${NSD_CreateRadioButton} 0 51u 100% 14u "Desktop + B70 engine 0.1.0 (Arc Pro B70 only, unverified)"
  Pop $B70Option
  ${NSD_CreateRadioButton} 0 71u 100% 14u "Desktop only (keep an existing engine or connect to a server)"
  Pop $DesktopOption
  ${If} $Existing != ""
    ${If} $Existing != "b70"
      EnableWindow $B70Option 0
    ${EndIf}
    ${If} $Existing != "xe-lpg"
      EnableWindow $LpgOption 0
    ${EndIf}
  ${EndIf}
  ${If} $Edition == "b70"
    ${NSD_Check} $B70Option
  ${ElseIf} $Edition == "xe-lpg"
    ${NSD_Check} $LpgOption
  ${Else}
    ${NSD_Check} $DesktopOption
  ${EndIf}
  ${NSD_CreateLabel} 0 98u 100% 48u "If selected, engine setup opens first. It offers user PATH and sign-in update checks, both on by default for a fresh install. Desktop follows automatically.$\r$\n$\r$\nModels and drivers are separate. Both apps uninstall independently."
  Pop $0
  nsDialogs::Show
FunctionEnd

Function EngineSelection
  StrCpy $Edition "desktop"
  ${NSD_GetState} $LpgOption $0
  ${If} $0 == ${BST_CHECKED}
    StrCpy $Edition "xe-lpg"
  ${EndIf}
  ${NSD_GetState} $B70Option $0
  ${If} $0 == ${BST_CHECKED}
    StrCpy $Edition "b70"
  ${EndIf}
FunctionEnd

Function InstallEngine
  ${If} $Edition == "desktop"
    Return
  ${EndIf}
  ${If} $Existing != ""
  ${AndIf} $Existing != $Edition
    SetErrorLevel 3
    Abort
  ${EndIf}
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  ${If} $Edition == "b70"
    File /oname=engine-setup.exe "${B70}"
  ${ElseIf} $Edition == "xe-lpg"
    File /oname=engine-setup.exe "${LPG}"
  ${Else}
    SetErrorLevel 3
    Abort
  ${EndIf}
  StrCpy $1 ""
  ${If} ${Silent}
    StrCpy $1 "/S"
  ${Else}
    HideWindow
  ${EndIf}
  ClearErrors
  ExecWait '"$PLUGINSDIR\engine-setup.exe" $1' $0
  ${If} ${Errors}
    StrCpy $0 2
  ${EndIf}
  ${Unless} ${Silent}
    BringToFront
  ${EndUnless}
  ReadRegStr $1 HKCU "${ENGINEKEY}" "Target"
  ${If} $0 != 0
  ${OrIf} $1 != $Edition
    MessageBox MB_ICONSTOP|MB_OK "Engine setup did not finish. Desktop setup will stop." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
FunctionEnd
