# Packaging and installers

Release packages contain compiled application/module binaries and assets. Rust,
Cargo, Node.js, and language SDKs belong only on build workers, never on an
employee endpoint.

## Output matrix

CI builds these native artifacts on their matching operating systems:

| Platform | Tauri outputs | WebView runtime |
| --- | --- | --- |
| Windows | NSIS `.exe` and MSI | `offlineInstaller` embeds the WebView2 installer |
| macOS | `.app` and DMG | operating-system WKWebView |
| Linux | AppImage and `deb` | WebKitGTK; the `deb` declares system dependencies |

The Windows offline installer is deliberately larger so first installation
does not need to download WebView2. The WebView runtime may update later through
normal operating-system/vendor security servicing.

## Build dependencies

All builders need the pinned stable Rust toolchain and Tauri CLI. Linux also
needs WebKitGTK 4.1, GTK 3, app-indicator, SVG, and packaging development tools.
Windows needs the MSVC toolchain/WiX support used by Tauri. macOS needs Xcode
command-line tools. CI checks out the configured `belf-sdk` branch beside
`belf-client` and fails unless its resolved Git object equals the pinned
SHA-256 revision, so Cargo resolves the runtime crates deterministically.

If `belf-sdk` is private, configure the `BELF_SDK_TOKEN` Actions secret with a
fine-grained token that has read-only Contents access to that repository. Do
not reuse a broad personal token. A public SDK needs no extra secret and falls
back to the job-scoped `GITHUB_TOKEN`. The workflow first initializes the SDK
checkout with Git SHA-256 support, fetches its named branch, and then detaches
the exact reviewed revision before compiling the client.

Build locally from `rust-client/apps/belf-desktop`:

```bash
cargo install tauri-cli --version 2.13.1 --locked
cargo tauri build \
  --features desktop-runtime
```

Unsigned development bundles are suitable only for testing. Production
releases must use the organization's Windows code-signing certificate, macOS
Developer ID/notarization credentials, protected CI environments, and immutable
release artifacts.

## Runtime payload verification

After extracting an installer payload, verify that it contains the desktop
binary and no developer toolchain executable:

```bash
./scripts/verify-runtime-package.sh /path/to/extracted/payload
```

The check rejects `rustc`, `cargo`, `rustup`, Node/npm, `dotnet`, and MSBuild
executables/directories. A self-contained C# monitoring module may contain the
.NET runtime libraries required by that module; it must not contain the .NET
SDK or a generic `dotnet` host.

CI extracts every produced `deb`, AppImage, MSI/NSIS payload, macOS app, and DMG
independently. Each extracted payload must contain the desktop executable, pass
the toolchain scan, and run `belf-desktop --self-test` with a sanitized `PATH`
before installers are eligible for upload. Pull requests and non-main branch
pushes build and verify the complete matrix without storing duplicate artifacts;
installer artifacts are uploaded only by a manual workflow run or a push to
`main`. Keep this check alongside antivirus, signature, SBOM, and
package-inventory verification; filename checks alone are not a substitute for
cryptographic package verification.

## Endpoint requirements

Employees install the signed package and, when native modules are enabled, the
signed self-contained module packages. They do not need a source checkout,
compiler, Rust/Cargo, Node.js, or the .NET SDK. Configuration and module data
live outside immutable program files and survive a module being disabled.
