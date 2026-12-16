!ifndef BELF_SERVICE_COMMANDS_INCLUDED
!define BELF_SERVICE_COMMANDS_INCLUDED

; NSIS $\" emits a quote; the preceding backslash must also reach sc.exe.
; The Windows argument parser then keeps binPath as one argument containing
; the quoted executable path followed by --auto-start.
!define BelfServiceCreateCommand '"$SYSDIR\sc.exe" create "${ServiceName}" binPath= "\$\"$INSTDIR\${ClientExe}\$\" --auto-start" start= auto obj= LocalSystem DisplayName= "${ServiceDisplayName}"'
!define BelfServiceConfigCommand '"$SYSDIR\sc.exe" config "${ServiceName}" binPath= "\$\"$INSTDIR\${ClientExe}\$\" --auto-start" start= auto obj= LocalSystem DisplayName= "${ServiceDisplayName}"'

!endif
