
; ============================================================
; BELF Client Installer (NSIS / Modern UI 2)
; ============================================================

Unicode True

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"

; ============================================================
; Build configuration
; ============================================================

!ifndef AppVersion
  !define AppVersion "2.0.3"
!endif

!ifndef BuildDir
  !define BuildDir "../../artifacts/client/build"
!endif

!ifndef OutputDir
  !define OutputDir "../../artifacts/client/installer"
!endif

!define AppName "BELF Client"
!define AppPublisher "BELF"
!define ClientExe "BELF.Client.exe"

!define AppURL "https://belf.uz/"
!define TermsURL "https://belf.uz/terms"

!define UninstallKey \
  "Software\Microsoft\Windows\CurrentVersion\Uninstall\BELFClient"

; ============================================================
; Setup
; ============================================================

Name "${AppName}"
OutFile "${OutputDir}/BELF_Client_${AppVersion}_Setup.exe"

InstallDir "$PROGRAMFILES64\BELF Client"

InstallDirRegKey HKLM \
  "Software\BELF\Client" "InstallDir"

RequestExecutionLevel admin

SetCompressor /SOLID lzma
SetCompressorDictSize 32

ShowInstDetails show
ShowUninstDetails show

BrandingText "BELF Client Installer"

; ============================================================
; Version information
; ============================================================

VIProductVersion "${AppVersion}.0"

VIAddVersionKey "ProductName" "${AppName}"
VIAddVersionKey "CompanyName" "${AppPublisher}"
VIAddVersionKey "FileVersion" "${AppVersion}"
VIAddVersionKey "ProductVersion" "${AppVersion}"

; ============================================================
; Modern UI
; ============================================================

!define MUI_ABORTWARNING

!define MUI_FINISHPAGE_RUN \
  "$INSTDIR\${ClientExe}"

!define MUI_FINISHPAGE_RUN_PARAMETERS \
  "--desktop"

!define MUI_FINISHPAGE_RUN_TEXT \
  "Запустить BELF Client"

; Installer pages

!insertmacro MUI_PAGE_WELCOME

Page custom AgreementPageCreate AgreementPageLeave

!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

; Uninstaller pages

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Language

!insertmacro MUI_LANGUAGE "Russian"

; ============================================================
; Variables
; ============================================================

Var AgreementCheckbox
Var AgreementLink
Var AgreementState

; ============================================================
; Agreement page
; ============================================================

Function AgreementPageCreate

  nsDialogs::Create 1018
  Pop $0

  ${If} $0 == error
    Abort
  ${EndIf}

  !insertmacro MUI_HEADER_TEXT \
    "Пользовательское соглашение" \
    "Ознакомьтесь с условиями перед продолжением установки."

  ${NSD_CreateLabel} \
    0 5u 100% 30u \
    "Перед установкой BELF Client необходимо ознакомиться с пользовательским соглашением."

  Pop $0

  ; Link to terms

  ${NSD_CreateLink} \
    0 45u 100% 15u \
    "Открыть Пользовательское соглашение"

  Pop $AgreementLink

  ${NSD_OnClick} \
    $AgreementLink AgreementLinkClick

  ; Required checkbox

  ${NSD_CreateCheckbox} \
    0 85u 100% 25u \
    "Я принимаю условия Пользовательского соглашения"

  Pop $AgreementCheckbox

  ${NSD_Uncheck} $AgreementCheckbox

  nsDialogs::Show

FunctionEnd

; ============================================================
; Open terms in browser
; ============================================================

Function AgreementLinkClick

  ClearErrors

  ExecShell "open" "${TermsURL}"

  IfErrors 0 +3
    MessageBox MB_ICONEXCLAMATION|MB_OK \
      "Не удалось открыть соглашение.$\r$\n${TermsURL}"

FunctionEnd

; ============================================================
; Validate agreement
; ============================================================

Function AgreementPageLeave

  ${NSD_GetState} \
    $AgreementCheckbox $AgreementState

  ${If} $AgreementState != ${BST_CHECKED}

    MessageBox MB_ICONINFORMATION|MB_OK \
      "Для продолжения установки необходимо принять Пользовательское соглашение."

    Abort

  ${EndIf}

FunctionEnd

; ============================================================
; Installation
; ============================================================

Section "Install"

  SetShellVarContext all

  SetOutPath "$INSTDIR"

  ; Copy build directory recursively

  File /r "${BuildDir}/*"

  ; Generate uninstaller

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; ==========================================================
  ; Shortcuts
  ; ==========================================================

  CreateDirectory "$SMPROGRAMS\BELF Client"

  CreateShortcut \
    "$SMPROGRAMS\BELF Client\BELF Client.lnk" \
    "$INSTDIR\${ClientExe}" \
    "--desktop"

  CreateShortcut \
    "$DESKTOP\BELF Client.lnk" \
    "$INSTDIR\${ClientExe}" \
    "--desktop"

  ; Clipboard agent startup (all users)

  CreateShortcut \
    "$SMSTARTUP\BELF Clipboard Metadata.lnk" \
    "$INSTDIR\${ClientExe}" \
    "--clipboard-agent" \
    "$INSTDIR\${ClientExe}" \
    0 \
    SW_SHOWNORMAL \
    "" \
    "BELF Clipboard Metadata"

  ; ==========================================================
  ; Application registry
  ; ==========================================================

  WriteRegStr HKLM \
    "Software\BELF\Client" \
    "InstallDir" "$INSTDIR"

  ; ==========================================================
  ; Windows Apps & Features
  ; ==========================================================

  WriteRegStr HKLM "${UninstallKey}" \
    "DisplayName" "${AppName}"

  WriteRegStr HKLM "${UninstallKey}" \
    "DisplayVersion" "${AppVersion}"

  WriteRegStr HKLM "${UninstallKey}" \
    "Publisher" "${AppPublisher}"

  WriteRegStr HKLM "${UninstallKey}" \
    "URLInfoAbout" "${AppURL}"

  WriteRegStr HKLM "${UninstallKey}" \
    "URLUpdateInfo" "${AppURL}"

  WriteRegStr HKLM "${UninstallKey}" \
    "HelpLink" "${AppURL}"

  WriteRegStr HKLM "${UninstallKey}" \
    "InstallLocation" "$INSTDIR"

  WriteRegStr HKLM "${UninstallKey}" \
    "DisplayIcon" "$INSTDIR\${ClientExe}"

  WriteRegStr HKLM "${UninstallKey}" \
    "UninstallString" '"$INSTDIR\Uninstall.exe"'

  WriteRegStr HKLM "${UninstallKey}" \
    "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'

  WriteRegDWORD HKLM "${UninstallKey}" \
    "NoModify" 1

  WriteRegDWORD HKLM "${UninstallKey}" \
    "NoRepair" 1

SectionEnd

; ============================================================
; Uninstallation
; ============================================================

Section "Uninstall"

  SetShellVarContext all

  ; Remove shortcuts

  Delete "$DESKTOP\BELF Client.lnk"

  Delete \
    "$SMPROGRAMS\BELF Client\BELF Client.lnk"

  RMDir "$SMPROGRAMS\BELF Client"

  Delete \
    "$SMSTARTUP\BELF Clipboard Metadata.lnk"

  ; Remove registry entries

  DeleteRegKey HKLM "${UninstallKey}"

  DeleteRegKey HKLM "Software\BELF\Client"

  ; Remove installed files

  RMDir /r "$INSTDIR"

SectionEnd
