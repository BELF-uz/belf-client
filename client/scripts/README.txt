BELF Client helper scripts

build-client.ps1          Canonical publish script; optional signed update ZIP
                         and NSIS installer. Read the repository README.
build/build-client.bat   Legacy build/test wrapper.
build/publish-exe.bat    Wrapper for build-client.ps1 -SkipInstaller.
setup/                   Windows service install and watchdog repair helpers.
update/                  Local/LAN update helpers for administrators.

No script is executed during repository extraction. Install/service/network
changes require running the relevant helper on the intended target machine.
The old hard-coded Ethernet server helper is excluded; use docs/LAN.md.
