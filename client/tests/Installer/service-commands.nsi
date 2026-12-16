; Exercise the production command strings through the Windows argument parser.
; No service is created or started by this test.
Unicode True
!ifdef TestTarget
  Target ${TestTarget}
!endif

!include "LogicLib.nsh"

!ifndef OutputDir
  !define OutputDir "."
!endif

!define ClientExe "BELF.Client.exe"
!define ServiceName "BELFClientAgent"
!define ServiceDisplayName "BELF Client Agent"
!include "${__FILEDIR__}\..\..\nsis\service-commands.nsh"

Name "BELF service command tests"
OutFile "${OutputDir}/service-command-tests.exe"
RequestExecutionLevel user
SilentInstall silent

!macro AssertArgument INDEX EXPECTED
  IntOp $3 ${INDEX} * ${NSIS_PTR_SIZE}
  System::Int64Op $2 + $3
  Pop $3
  System::Call '*$3(p .r4)'
  System::Call '*$4(&w${NSIS_MAX_STRLEN} .r5)'
  StrCpy $6 '${EXPECTED}'
  ${If} $5 != $6
    FileWriteUTF16LE $R9 'FAIL argument ${INDEX}: expected <$6>, got <$5>$\r$\n'
    System::Call 'kernel32::LocalFree(p r2)'
    FileClose $R9
    SetErrorLevel 1
    Quit
  ${EndIf}
!macroend

Function AssertServiceCommand
  System::Call 'shell32::CommandLineToArgvW(w r0, *i .r1) p.r2'
  ${If} $2 == 0
  ${OrIf} $1 != 11
    FileWriteUTF16LE $R9 'FAIL expected 11 arguments, got $1: $0$\r$\n'
    System::Call 'kernel32::LocalFree(p r2)'
    FileClose $R9
    SetErrorLevel 1
    Quit
  ${EndIf}

  !insertmacro AssertArgument 0 "$SYSDIR\sc.exe"
  !insertmacro AssertArgument 1 "$R0"
  !insertmacro AssertArgument 2 "${ServiceName}"
  !insertmacro AssertArgument 3 "binPath="
  !insertmacro AssertArgument 4 '"$INSTDIR\${ClientExe}" --auto-start'
  !insertmacro AssertArgument 5 "start="
  !insertmacro AssertArgument 6 "auto"
  !insertmacro AssertArgument 7 "obj="
  !insertmacro AssertArgument 8 "LocalSystem"
  !insertmacro AssertArgument 9 "DisplayName="
  !insertmacro AssertArgument 10 "${ServiceDisplayName}"

  System::Call 'kernel32::LocalFree(p r2)'
  FileWriteUTF16LE $R9 'PASS $R0: $INSTDIR$\r$\n'
FunctionEnd

!macro TestServiceCommands DIRECTORY
  StrCpy $INSTDIR '${DIRECTORY}'
  StrCpy $R0 "create"
  StrCpy $0 '${BelfServiceCreateCommand}'
  Call AssertServiceCommand
  StrCpy $R0 "config"
  StrCpy $0 '${BelfServiceConfigCommand}'
  Call AssertServiceCommand
!macroend

Section
  FileOpen $R9 "$EXEDIR\service-command-tests.txt" w
  !insertmacro TestServiceCommands "C:\Program Files\BELF Client"
  !insertmacro TestServiceCommands "C:\Программы\BELF Клиент"
  !insertmacro TestServiceCommands "D:\Company Apps (x64)\BELF Client"
  !insertmacro TestServiceCommands "C:\BELF"
  FileClose $R9
  SetErrorLevel 0
SectionEnd
