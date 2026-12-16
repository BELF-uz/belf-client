; ============================================================
; BELF Client Installer (NSIS / Modern UI 2)
; ============================================================

Unicode True

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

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

!ifndef AppIcon
  ; Windows ICO rendered from ../assets/BelfProgramIcon.svg.
  !define AppIcon "../assets/BelfProgramIcon.ico"
!endif

!ifndef WebView2Bootstrapper
  !error "WebView2Bootstrapper must point to the signed Microsoft Evergreen bootstrapper."
!endif

!ifndef SaasServerUrl
  !define SaasServerUrl "https://cloud.belf.uz"
!endif
!ifndef SaasWebUrl
  !define SaasWebUrl "https://cloud.belf.uz"
!endif
!ifndef SaasSupabaseUrl
  !define SaasSupabaseUrl "https://uxvsybswaxxkqrwjqmnt.supabase.co"
!endif

!define AppName "BELF Client"
!define AppPublisher "BELF"
!define ClientExe "BELF.Client.exe"
!define DesktopExe "BELF.Desktop.exe"
!define ServiceName "BELFClientAgent"
!define ServiceDisplayName "BELF Client Agent"

!include "service-commands.nsh"

!define AppURL "https://belf.uz/"
!define TermsUrlEnglish "https://belf.uz/en/legal/terms/"
!define TermsUrlRussian "https://belf.uz/ru/legal/terms/"

!define UninstallKey \
  "Software\Microsoft\Windows\CurrentVersion\Uninstall\BELFClient"

; ============================================================
; Setup
; ============================================================

Name "${AppName}"
OutFile "${OutputDir}/BELF_Client_${AppVersion}_win-x64_Setup.exe"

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
VIAddVersionKey "FileDescription" "${AppName} Installer"
VIAddVersionKey "LegalCopyright" "Copyright ${AppPublisher}"
VIAddVersionKey "FileVersion" "${AppVersion}"
VIAddVersionKey "ProductVersion" "${AppVersion}"

; ============================================================
; Modern UI
; ============================================================

!define MUI_ICON "${AppIcon}"
!define MUI_UNICON "${AppIcon}"
!define MUI_ABORTWARNING
!define MUI_LANGDLL_REGISTRY_ROOT "HKLM"
!define MUI_LANGDLL_REGISTRY_KEY "Software\BELF\Client"
!define MUI_LANGDLL_REGISTRY_VALUENAME "InstallerLanguage"
!define MUI_LANGDLL_ALWAYSSHOW
!define MUI_LANGDLL_WINDOWTITLE "Setup language / Язык установки"
!define MUI_LANGDLL_INFO "Select a language / Выберите язык."

!define MUI_FINISHPAGE_RUN \
  "$INSTDIR\${ClientExe}"

!define MUI_FINISHPAGE_RUN_PARAMETERS \
  "--desktop"

!define MUI_FINISHPAGE_RUN_TEXT \
  "$(LaunchClient)"

; Installer pages

!insertmacro MUI_PAGE_WELCOME

Page custom AgreementPageCreate AgreementPageLeave

Page custom ServerPageCreate ServerPageLeave

!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

; Uninstaller pages

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Language

; The first MUI language is the default language.
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Russian"

; Custom installer text

LangString LaunchClient ${LANG_RUSSIAN} "Запустить BELF Client"
LangString LaunchClient ${LANG_ENGLISH} "Launch BELF Client"

LangString AgreementTitle ${LANG_RUSSIAN} "Пользовательское соглашение"
LangString AgreementTitle ${LANG_ENGLISH} "Terms of Use"
LangString AgreementSubtitle ${LANG_RUSSIAN} "Ознакомьтесь с условиями перед продолжением установки."
LangString AgreementSubtitle ${LANG_ENGLISH} "Review the terms before continuing the installation."
LangString AgreementIntro ${LANG_RUSSIAN} "Перед установкой BELF Client необходимо ознакомиться с пользовательским соглашением."
LangString AgreementIntro ${LANG_ENGLISH} "Before installing BELF Client, please review the Terms of Use."
LangString AgreementOpen ${LANG_RUSSIAN} "Открыть Пользовательское соглашение"
LangString AgreementOpen ${LANG_ENGLISH} "Open the Terms of Use"
LangString AgreementAccept ${LANG_RUSSIAN} "Я принимаю условия Пользовательского соглашения"
LangString AgreementAccept ${LANG_ENGLISH} "I accept the Terms of Use"
LangString AgreementTermsUrl ${LANG_RUSSIAN} "${TermsUrlRussian}"
LangString AgreementTermsUrl ${LANG_ENGLISH} "${TermsUrlEnglish}"
LangString AgreementOpenFailed ${LANG_RUSSIAN} "Не удалось открыть соглашение."
LangString AgreementOpenFailed ${LANG_ENGLISH} "Unable to open the Terms of Use."
LangString AgreementRequired ${LANG_RUSSIAN} "Для продолжения установки необходимо принять Пользовательское соглашение."
LangString AgreementRequired ${LANG_ENGLISH} "You must accept the Terms of Use to continue."

LangString ServerTitle ${LANG_RUSSIAN} "Подключение к серверу"
LangString ServerTitle ${LANG_ENGLISH} "Server connection"
LangString ServerSubtitle ${LANG_RUSSIAN} "Выберите сервер, с которого BELF Client будет открывать WebUI."
LangString ServerSubtitle ${LANG_ENGLISH} "Select the server that BELF Client will use to open the Web UI."
LangString ServerModeLabel ${LANG_RUSSIAN} "Режим подключения:"
LangString ServerModeLabel ${LANG_ENGLISH} "Connection mode:"
LangString CustomServerOption ${LANG_RUSSIAN} "Собственный сервер (Custom / Self-hosted)"
LangString CustomServerOption ${LANG_ENGLISH} "Custom server (Self-hosted)"
LangString CustomServerAddress ${LANG_RUSSIAN} "Адрес собственного сервера:"
LangString CustomServerAddress ${LANG_ENGLISH} "Custom server address:"
LangString CustomServerHint ${LANG_RUSSIAN} "Например: https://belf.company.uz или http://192.168.1.5:8080$\r$\nWebUI будет открыт с этого же сервера. Путь /api указывать необязательно."
LangString CustomServerHint ${LANG_ENGLISH} "Example: https://belf.company.uz or http://192.168.1.5:8080$\r$\nThe Web UI will open from this server. The /api path is optional."
LangString ServerRequired ${LANG_RUSSIAN} "Введите адрес собственного сервера."
LangString ServerRequired ${LANG_ENGLISH} "Enter the custom server address."
LangString ServerSchemeRequired ${LANG_RUSSIAN} "Адрес сервера должен начинаться с http:// или https://."
LangString ServerSchemeRequired ${LANG_ENGLISH} "The server address must start with http:// or https://."
LangString ServerHostRequired ${LANG_RUSSIAN} "После http:// или https:// укажите имя или IP-адрес сервера."
LangString ServerHostRequired ${LANG_ENGLISH} "Enter a server name or IP address after http:// or https://."

LangString ConfigurationSaveFailed ${LANG_RUSSIAN} "Не удалось сохранить адрес сервера в конфигурации BELF Client (код $0)."
LangString ConfigurationSaveFailed ${LANG_ENGLISH} "Unable to save the server address to the BELF Client configuration (exit code $0)."
LangString ConfigurationMissing ${LANG_RUSSIAN} "В установочном пакете отсутствует appsettings.json."
LangString ConfigurationMissing ${LANG_ENGLISH} "The installation package does not contain appsettings.json."
LangString ServiceRegistrationFailed ${LANG_RUSSIAN} "Не удалось зарегистрировать службу BELF Client (код $0)."
LangString ServiceRegistrationFailed ${LANG_ENGLISH} "Unable to register the BELF Client service (exit code $0)."
LangString WebView2Installing ${LANG_RUSSIAN} "Установка Microsoft Edge WebView2 Runtime..."
LangString WebView2Installing ${LANG_ENGLISH} "Installing Microsoft Edge WebView2 Runtime..."
LangString WebView2InstallFailed ${LANG_RUSSIAN} "Не удалось установить Microsoft Edge WebView2 Runtime (код $1). Установка BELF остановлена без замены существующего клиента."
LangString WebView2InstallFailed ${LANG_ENGLISH} "Microsoft Edge WebView2 Runtime could not be installed (exit code $1). BELF setup stopped before replacing the existing client."

; ============================================================
; Variables
; ============================================================

Var AgreementCheckbox
Var AgreementLink
Var AgreementState

Var ServerMode
Var ServerUrl
Var CustomServerUrl
Var ServerModeSaasRadio
Var ServerModeCustomRadio
Var ServerUrlText
Var ServerValidationError
Var WebView2Version

; ============================================================
; Initial server selection and silent-install parameters
; ============================================================

Function .onInit

  !insertmacro MUI_LANGDLL_DISPLAY

  StrCpy $ServerMode "SaaS"
  StrCpy $ServerUrl "${SaasServerUrl}"
  StrCpy $CustomServerUrl ""
  StrCpy $5 ""

  ; Preserve the previous selection during an upgrade.

  ClearErrors
  ReadRegStr $0 HKLM "Software\BELF\Client" "ServerMode"
  ${IfNot} ${Errors}
    StrCpy $5 $0
    ${If} $0 == "Custom"
      StrCpy $ServerMode "Custom"
    ${EndIf}
  ${EndIf}

  ClearErrors
  ReadRegStr $1 HKLM "Software\BELF\Client" "ServerUrl"
  ${IfNot} ${Errors}
    ${If} $1 != ""
      StrCpy $ServerUrl $1
      ${If} $5 == ""
      ${AndIf} $1 != "${SaasServerUrl}"
        StrCpy $ServerMode "Custom"
      ${EndIf}
      ${If} $ServerMode == "Custom"
        StrCpy $CustomServerUrl $1
      ${EndIf}
    ${EndIf}
  ${EndIf}

  ; Supported unattended syntax:
  ;   /S /ServerMode=SaaS
  ;   /S /ServerMode=Custom /ServerUrl=https://belf.company.example

  ${GetParameters} $2

  ClearErrors
  ${GetOptions} $2 "/ServerMode=" $3
  ${IfNot} ${Errors}
    ${If} $3 == "Custom"
    ${OrIf} $3 == "custom"
      StrCpy $ServerMode "Custom"
      StrCpy $ServerUrl $CustomServerUrl
    ${ElseIf} $3 == "SaaS"
    ${OrIf} $3 == "saas"
      StrCpy $ServerMode "SaaS"
      StrCpy $ServerUrl "${SaasServerUrl}"
    ${EndIf}
  ${EndIf}

  ClearErrors
  ${GetOptions} $2 "/ServerUrl=" $3
  ${IfNot} ${Errors}
    ${If} $3 != ""
      StrCpy $ServerMode "Custom"
      StrCpy $ServerUrl $3
      StrCpy $CustomServerUrl $3
    ${EndIf}
  ${EndIf}

  ; Compatibility with the parameters used by the previous installer.

  ClearErrors
  ${GetOptions} $2 "/ServerAddress=" $3
  ${IfNot} ${Errors}
    ${If} $3 != ""
      StrCpy $4 "8080"
      ClearErrors
      ${GetOptions} $2 "/ServerPort=" $5
      ${IfNot} ${Errors}
        ${If} $5 != ""
          StrCpy $4 $5
        ${EndIf}
      ${EndIf}
      StrCpy $ServerMode "Custom"
      StrCpy $ServerUrl "http://$3:$4"
      StrCpy $CustomServerUrl $ServerUrl
    ${EndIf}
  ${EndIf}

FunctionEnd

Function .onInstFailed

  SetErrorLevel 1
  Quit

FunctionEnd

Function un.onInit

  !insertmacro MUI_UNGETLANGUAGE

FunctionEnd

; ============================================================
; Embedded WebView2 prerequisite
; ============================================================

Function CheckWebView2Runtime

  StrCpy $WebView2Version ""
  SetRegView 32
  ClearErrors
  ReadRegStr $WebView2Version HKLM \
    "Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" \
    "pv"
  ${If} $WebView2Version != ""
  ${AndIf} $WebView2Version != "0.0.0.0"
    Push 1
    Return
  ${EndIf}

  ClearErrors
  ReadRegStr $WebView2Version HKCU \
    "Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" \
    "pv"
  ${If} $WebView2Version != ""
  ${AndIf} $WebView2Version != "0.0.0.0"
    Push 1
    Return
  ${EndIf}

  Push 0

FunctionEnd

Function EnsureWebView2Runtime

  Call CheckWebView2Runtime
  Pop $0
  ${If} $0 == 1
    Return
  ${EndIf}

  DetailPrint "$(WebView2Installing)"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File /oname=MicrosoftEdgeWebview2Setup.exe "${WebView2Bootstrapper}"
  ExecWait '"$PLUGINSDIR\MicrosoftEdgeWebview2Setup.exe" /silent /install' $1
  Delete "$PLUGINSDIR\MicrosoftEdgeWebview2Setup.exe"

  ${If} $1 == 0
    Call CheckWebView2Runtime
    Pop $0
  ${Else}
    StrCpy $0 0
  ${EndIf}

  ${If} $0 != 1
    MessageBox MB_ICONSTOP|MB_OK "$(WebView2InstallFailed)"
    SetErrorLevel 1
    Quit
  ${EndIf}

FunctionEnd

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
    "$(AgreementTitle)" \
    "$(AgreementSubtitle)"

  ${NSD_CreateLabel} \
    0 5u 100% 30u \
    "$(AgreementIntro)"

  Pop $0

  ; Link to terms

  ${NSD_CreateLink} \
    0 45u 100% 15u \
    "$(AgreementOpen)"

  Pop $AgreementLink

  ${NSD_OnClick} \
    $AgreementLink AgreementLinkClick

  ; Required checkbox

  ${NSD_CreateCheckbox} \
    0 85u 100% 25u \
    "$(AgreementAccept)"

  Pop $AgreementCheckbox

  ${NSD_Uncheck} $AgreementCheckbox

  nsDialogs::Show

FunctionEnd

; ============================================================
; Open terms in browser
; ============================================================

Function AgreementLinkClick

  ClearErrors

  ExecShell "open" "$(AgreementTermsUrl)"

  IfErrors 0 +3
    MessageBox MB_ICONEXCLAMATION|MB_OK \
      "$(AgreementOpenFailed)$\r$\n$(AgreementTermsUrl)"

FunctionEnd

; ============================================================
; Validate agreement
; ============================================================

Function AgreementPageLeave

  ${NSD_GetState} \
    $AgreementCheckbox $AgreementState

  ${If} $AgreementState != ${BST_CHECKED}

    MessageBox MB_ICONINFORMATION|MB_OK \
      "$(AgreementRequired)"

    Abort

  ${EndIf}

FunctionEnd

; ============================================================
; Server and WebUI selection page
; ============================================================

Function ServerPageCreate

  nsDialogs::Create 1018
  Pop $0

  ${If} $0 == error
    Abort
  ${EndIf}

  !insertmacro MUI_HEADER_TEXT \
    "$(ServerTitle)" \
    "$(ServerSubtitle)"

  ${NSD_CreateLabel} \
    0 2u 100% 20u \
    "$(ServerModeLabel)"
  Pop $0

  ${NSD_CreateRadioButton} \
    0 25u 100% 18u \
    "BELF Cloud (SaaS) — ${SaasWebUrl}"
  Pop $ServerModeSaasRadio
  ${NSD_OnClick} $ServerModeSaasRadio ServerModeChanged

  ; The Supabase endpoint is applied during configuration but is intentionally
  ; not exposed on the public server-selection page.

  ${NSD_CreateRadioButton} \
    0 50u 100% 18u \
    "$(CustomServerOption)"
  Pop $ServerModeCustomRadio
  ${NSD_OnClick} $ServerModeCustomRadio ServerModeChanged

  ${NSD_CreateLabel} \
    0 78u 100% 18u \
    "$(CustomServerAddress)"
  Pop $0

  ${NSD_CreateText} \
    0 98u 100% 13u \
    "$CustomServerUrl"
  Pop $ServerUrlText

  ${NSD_CreateLabel} \
    0 120u 100% 28u \
    "$(CustomServerHint)"
  Pop $0

  ${If} $ServerMode == "Custom"
    ${NSD_Check} $ServerModeCustomRadio
    EnableWindow $ServerUrlText 1
  ${Else}
    ${NSD_Check} $ServerModeSaasRadio
    EnableWindow $ServerUrlText 0
  ${EndIf}

  nsDialogs::Show

FunctionEnd

Function ServerModeChanged

  ${NSD_GetState} $ServerModeCustomRadio $0

  ${If} $0 == ${BST_CHECKED}
    EnableWindow $ServerUrlText 1
  ${Else}
    EnableWindow $ServerUrlText 0
  ${EndIf}

FunctionEnd

Function ValidateServerUrl

  StrCpy $ServerValidationError ""

  ${If} $ServerUrl == ""
    StrCpy $ServerValidationError \
      "$(ServerRequired)"
    Return
  ${EndIf}

  StrCpy $0 $ServerUrl 7
  StrCpy $1 $ServerUrl 8
  ${If} $0 == "http://"
    StrCpy $2 $ServerUrl "" 7
  ${ElseIf} $1 == "https://"
    StrCpy $2 $ServerUrl "" 8
  ${Else}
    StrCpy $ServerValidationError \
      "$(ServerSchemeRequired)"
    Return
  ${EndIf}

  ${If} $2 == ""
    StrCpy $ServerValidationError \
      "$(ServerHostRequired)"
  ${EndIf}

FunctionEnd

Function ServerPageLeave

  ${NSD_GetState} $ServerModeSaasRadio $0

  ${If} $0 == ${BST_CHECKED}
    StrCpy $ServerMode "SaaS"
    StrCpy $ServerUrl "${SaasServerUrl}"
  ${Else}
    StrCpy $ServerMode "Custom"
    ${NSD_GetText} $ServerUrlText $CustomServerUrl
    StrCpy $ServerUrl $CustomServerUrl
  ${EndIf}

  Call ValidateServerUrl
  ${If} $ServerValidationError != ""
    MessageBox MB_ICONEXCLAMATION|MB_OK "$ServerValidationError"
    Abort
  ${EndIf}

FunctionEnd

; ============================================================
; Save the selected server in the installed JSON configuration
; ============================================================

Function WriteServerConfiguration

  WriteRegStr HKLM "Software\BELF\Client" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "Software\BELF\Client" "ServerMode" "$ServerMode"
  WriteRegStr HKLM "Software\BELF\Client" "ServerUrl" "$ServerUrl"
  ${If} $ServerMode == "SaaS"
    WriteRegStr HKLM "Software\BELF\Client" "DeploymentMode" "SaaS"
    WriteRegStr HKLM "Software\BELF\Client" "WebUrl" "${SaasWebUrl}"
    WriteRegStr HKLM "Software\BELF\Client" "ApiUrl" "${SaasServerUrl}"
    WriteRegStr HKLM "Software\BELF\Client" "SupabaseUrl" "${SaasSupabaseUrl}"
  ${Else}
    WriteRegStr HKLM "Software\BELF\Client" "DeploymentMode" "SelfHosted"
    WriteRegStr HKLM "Software\BELF\Client" "WebUrl" "$ServerUrl"
    WriteRegStr HKLM "Software\BELF\Client" "ApiUrl" "$ServerUrl"
    WriteRegStr HKLM "Software\BELF\Client" "SupabaseUrl" ""
  ${EndIf}

  IfFileExists "$INSTDIR\appsettings.json" 0 ServerConfigMissing

  ; Keep user input out of the command line. The embedded script reads the
  ; registry and updates JSON as strict UTF-8 without relying on console code pages.

  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File /oname=configure-client.ps1 "configure-client.ps1"
  SetOutPath "$INSTDIR"

  nsExec::Exec '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\configure-client.ps1"'
  Pop $0
  Delete "$PLUGINSDIR\configure-client.ps1"

  ${If} $0 != 0
    MessageBox MB_ICONSTOP|MB_OK \
      "$(ConfigurationSaveFailed)"
    SetErrorLevel 1
    Quit
  ${EndIf}

  Return

ServerConfigMissing:
  MessageBox MB_ICONSTOP|MB_OK \
    "$(ConfigurationMissing)"
  SetErrorLevel 1
  Quit

FunctionEnd

; ============================================================
; Installation
; ============================================================

Section "Install"

  SetShellVarContext all

  ; The application never falls back to an external browser. Install the
  ; official Evergreen runtime before touching an existing BELF installation.
  Call EnsureWebView2Runtime

  ; Stop every installed client process before replacing the Native AOT binary.
  ; Do not stream localized tool output through nsExec: Windows console and
  ; NSIS use different code pages on some systems.

  nsExec::Exec '"$SYSDIR\sc.exe" stop "${ServiceName}"'
  Pop $0
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM "${ClientExe}" /T'
  Pop $0
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM "${DesktopExe}" /T'
  Pop $0
  nsExec::Exec '"$SYSDIR\schtasks.exe" /Delete /F /TN "BelfProctor"'
  Pop $0
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "BelfProctor"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.ps1"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.vbs"
  Sleep 2000

  SetOutPath "$INSTDIR"

  ; Copy build directory recursively

  ; Preserve the original configuration across retries after a failed install.
  IfFileExists "$INSTDIR\appsettings.previous.json" ClientConfigBackupReady 0
  IfFileExists "$INSTDIR\appsettings.json" 0 ClientConfigBackupReady
  Rename "$INSTDIR\appsettings.json" "$INSTDIR\appsettings.previous.json"

ClientConfigBackupReady:

  File /r "${BuildDir}\*.*"

  ; Apply server selection before the application can be launched.

  Call ValidateServerUrl
  ${If} $ServerValidationError != ""
    MessageBox MB_ICONSTOP|MB_OK "$ServerValidationError"
    SetErrorLevel 1
    Quit
  ${EndIf}

  Call WriteServerConfiguration

  ; NSIS is the only supported installer. Register and configure the service
  ; here so no copied .bat/.ps1 installation helpers are required.

  nsExec::Exec '${BelfServiceCreateCommand}'
  Pop $0
  ; ERROR_SERVICE_EXISTS (1073) is expected when upgrading or retrying.
  ${If} $0 != 0
  ${AndIf} $0 != 1073
    MessageBox MB_ICONSTOP|MB_OK "$(ServiceRegistrationFailed)"
    SetErrorLevel 1
    Quit
  ${EndIf}

  nsExec::Exec '${BelfServiceConfigCommand}'
  Pop $0
  ${If} $0 != 0
    MessageBox MB_ICONSTOP|MB_OK "$(ServiceRegistrationFailed)"
    SetErrorLevel 1
    Quit
  ${EndIf}
  nsExec::Exec '"$SYSDIR\sc.exe" description "${ServiceName}" "BELF corporate workspace and endpoint agent"'
  Pop $0
  nsExec::Exec '"$SYSDIR\sc.exe" failure "${ServiceName}" reset= 86400 actions= restart/5000/restart/10000/restart/30000'
  Pop $0
  nsExec::Exec '"$SYSDIR\sc.exe" start "${ServiceName}"'
  Pop $0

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

  ; Per-session activity capture must run in the employee's interactive
  ; Windows session. HKLM Run starts it for every user and is also repaired by
  ; the system service after a versioned in-app update.

  WriteRegStr HKLM \
    "Software\Microsoft\Windows\CurrentVersion\Run" \
    "BELF Employee Session Agent" \
    '"$INSTDIR\${ClientExe}" --session-agent'

  Exec '"$INSTDIR\${ClientExe}" --session-agent'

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

  ; Stop and remove the service before deleting its executable.

  nsExec::Exec '"$SYSDIR\sc.exe" stop "${ServiceName}"'
  Pop $0
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM "${ClientExe}" /T'
  Pop $0
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM "${DesktopExe}" /T'
  Pop $0
  nsExec::Exec '"$SYSDIR\schtasks.exe" /Delete /F /TN "BelfProctor"'
  Pop $0
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "BelfProctor"
  DeleteRegValue HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "BELF Employee Session Agent"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.ps1"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.vbs"
  Sleep 1500
  nsExec::Exec '"$SYSDIR\sc.exe" delete "${ServiceName}"'
  Pop $0

  ; Remove shortcuts

  Delete "$DESKTOP\BELF Client.lnk"

  Delete \
    "$SMPROGRAMS\BELF Client\BELF Client.lnk"

  RMDir "$SMPROGRAMS\BELF Client"

  Delete \
    "$SMSTARTUP\BELF Clipboard Metadata.lnk"

  Delete \
    "$SMSTARTUP\BELF Employee Session Agent.lnk"

  ; Remove registry entries

  DeleteRegKey HKLM "${UninstallKey}"

  DeleteRegKey HKLM "Software\BELF\Client"

  ; Remove installed files

  RMDir /r "$INSTDIR"

SectionEnd
