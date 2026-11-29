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
!define ServiceName "BELFClientAgent"
!define ServiceDisplayName "BELF Client Agent"

!define AppURL "https://belf.uz/"
!define TermsURL "https://belf.uz/terms"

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

Page custom ServerPageCreate ServerPageLeave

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

Var ServerMode
Var ServerUrl
Var CustomServerUrl
Var ServerModeSaasRadio
Var ServerModeCustomRadio
Var ServerUrlText
Var ServerValidationError

; ============================================================
; Initial server selection and silent-install parameters
; ============================================================

Function .onInit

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
; Server and WebUI selection page
; ============================================================

Function ServerPageCreate

  nsDialogs::Create 1018
  Pop $0

  ${If} $0 == error
    Abort
  ${EndIf}

  !insertmacro MUI_HEADER_TEXT \
    "Подключение к серверу" \
    "Выберите сервер, с которого BELF Client будет открывать WebUI."

  ${NSD_CreateLabel} \
    0 2u 100% 20u \
    "Режим подключения:"
  Pop $0

  ${NSD_CreateRadioButton} \
    0 25u 100% 18u \
    "BELF Cloud (SaaS) — ${SaasWebUrl}"
  Pop $ServerModeSaasRadio
  ${NSD_OnClick} $ServerModeSaasRadio ServerModeChanged

  ${NSD_CreateLabel} \
    15u 43u 95% 18u \
    "Supabase API: ${SaasSupabaseUrl}"
  Pop $0

  ${NSD_CreateRadioButton} \
    0 65u 100% 18u \
    "Собственный сервер (Custom / Self-hosted)"
  Pop $ServerModeCustomRadio
  ${NSD_OnClick} $ServerModeCustomRadio ServerModeChanged

  ${NSD_CreateLabel} \
    0 90u 100% 18u \
    "Адрес собственного сервера:"
  Pop $0

  ${NSD_CreateText} \
    0 110u 100% 13u \
    "$CustomServerUrl"
  Pop $ServerUrlText

  ${NSD_CreateLabel} \
    0 132u 100% 28u \
    "Например: https://belf.company.uz или http://192.168.1.5:8080$\r$\nWebUI будет открыт с этого же сервера. Путь /api указывать необязательно."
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
      "Введите адрес собственного сервера."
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
      "Адрес сервера должен начинаться с http:// или https://."
    Return
  ${EndIf}

  ${If} $2 == ""
    StrCpy $ServerValidationError \
      "После http:// или https:// укажите имя или IP-адрес сервера."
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

  ; Read the URL back from the registry so user input is never interpolated
  ; into the PowerShell command. ConvertTo-Json also performs JSON escaping.

  nsExec::ExecToLog '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$$ErrorActionPreference=$\'Stop$\'; $$s=Get-ItemProperty -LiteralPath $\'HKLM:\Software\BELF\Client$\'; $$p=Join-Path $$s.InstallDir $\'appsettings.json$\'; $$old=Join-Path $$s.InstallDir $\'appsettings.previous.json$\'; $$c=Get-Content -LiteralPath $$p -Raw|ConvertFrom-Json; if($$null-eq $$c.ProctorSettings){$$c|Add-Member -NotePropertyName ProctorSettings -NotePropertyValue ([pscustomobject]@{})}; function SetP($$n,$$v){if($$c.ProctorSettings.PSObject.Properties.Name -contains $$n){$$c.ProctorSettings.$$n=$$v}else{$$c.ProctorSettings|Add-Member -NotePropertyName $$n -NotePropertyValue $$v}}; $$id=$$null;$$key=$$null;if(Test-Path $$old){try{$$o=Get-Content -LiteralPath $$old -Raw|ConvertFrom-Json;$$id=$$o.ProctorSettings.ClientId;$$key=$$o.ProctorSettings.EncryptionKey}catch{}};if([string]::IsNullOrWhiteSpace($$id)){$$id=[guid]::NewGuid().ToString()};if([string]::IsNullOrWhiteSpace($$key)){$$b=New-Object byte[] 32;[Security.Cryptography.RandomNumberGenerator]::Fill($$b);$$key=[Convert]::ToBase64String($$b)};SetP $\'DeploymentMode$\' $$s.DeploymentMode;SetP $\'WebUrl$\' $$s.WebUrl;SetP $\'ApiUrl$\' $$s.ApiUrl;SetP $\'SupabaseUrl$\' $$s.SupabaseUrl;SetP $\'ServerUrl$\' $$s.ApiUrl;SetP $\'ClientId$\' $$id;SetP $\'EncryptionKey$\' $$key;[IO.File]::WriteAllText($$p,($$c|ConvertTo-Json -Depth 32),[Text.UTF8Encoding]::new($$false));Remove-Item -LiteralPath $$old -Force -ErrorAction SilentlyContinue"'
  Pop $0

  ${If} $0 != 0
    MessageBox MB_ICONSTOP|MB_OK \
      "Не удалось сохранить адрес сервера в конфигурации BELF Client (код $0)."
    SetErrorLevel 1
    Abort
  ${EndIf}

  Return

ServerConfigMissing:
  MessageBox MB_ICONSTOP|MB_OK \
    "В установочном пакете отсутствует appsettings.json."
  SetErrorLevel 1
  Abort

FunctionEnd

; ============================================================
; Installation
; ============================================================

Section "Install"

  SetShellVarContext all

  ; Stop every installed client process before replacing the Native AOT binary.

  nsExec::ExecToLog '"$SYSDIR\sc.exe" stop "${ServiceName}"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /F /IM "${ClientExe}" /T'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\schtasks.exe" /Delete /F /TN "BelfProctor"'
  Pop $0
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "BelfProctor"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.ps1"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.vbs"
  Sleep 2000

  SetOutPath "$INSTDIR"

  ; Copy build directory recursively

  Delete "$INSTDIR\appsettings.previous.json"
  IfFileExists "$INSTDIR\appsettings.json" 0 +2
    Rename "$INSTDIR\appsettings.json" "$INSTDIR\appsettings.previous.json"

  File /r "${BuildDir}\*.*"

  ; Apply server selection before the application can be launched.

  Call ValidateServerUrl
  ${If} $ServerValidationError != ""
    MessageBox MB_ICONSTOP|MB_OK "$ServerValidationError"
    SetErrorLevel 1
    Abort
  ${EndIf}

  Call WriteServerConfiguration

  ; NSIS is the only supported installer. Register and configure the service
  ; here so no copied .bat/.ps1 installation helpers are required.

  nsExec::ExecToLog '"$SYSDIR\sc.exe" create "${ServiceName}" binPath= "$\"$INSTDIR\${ClientExe}$\" --auto-start" start= auto DisplayName= "${ServiceDisplayName}"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\sc.exe" config "${ServiceName}" binPath= "$\"$INSTDIR\${ClientExe}$\" --auto-start" start= auto obj= LocalSystem DisplayName= "${ServiceDisplayName}"'
  Pop $0
  ${If} $0 != 0
    MessageBox MB_ICONSTOP|MB_OK "Не удалось зарегистрировать службу BELF Client (код $0)."
    SetErrorLevel 1
    Abort
  ${EndIf}
  nsExec::ExecToLog '"$SYSDIR\sc.exe" description "${ServiceName}" "BELF corporate workspace and endpoint agent"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\sc.exe" failure "${ServiceName}" reset= 86400 actions= restart/5000/restart/10000/restart/30000'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\sc.exe" start "${ServiceName}"'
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

  nsExec::ExecToLog '"$SYSDIR\sc.exe" stop "${ServiceName}"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /F /IM "${ClientExe}" /T'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\schtasks.exe" /Delete /F /TN "BelfProctor"'
  Pop $0
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "BelfProctor"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.ps1"
  Delete "$LOCALAPPDATA\BelfProctor\watchdog.vbs"
  Sleep 1500
  nsExec::ExecToLog '"$SYSDIR\sc.exe" delete "${ServiceName}"'
  Pop $0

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
