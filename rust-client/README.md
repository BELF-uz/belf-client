# BELF Rust WebView client

This directory contains the new, clean BELF desktop client. It is a small
Tauri 2 WebView shell backed by a testable Rust core and the language-neutral
BELF Module Protocol v1. The existing C# client remains unchanged while its
monitoring behavior is mirrored into a separately installable module.

Rust and Cargo are build-time dependencies. Employees who install a released
BELF package do not need Rust, Cargo, Node.js, or the .NET SDK. Windows bundles
also carry the offline WebView2 installer; macOS uses the operating system
WebKit runtime, and Linux packages declare the WebKitGTK runtime dependency.

## Repository layout

- `crates/belf-client-core/` owns configuration, navigation policy, the narrow
  WebView bridge, registry discovery, and out-of-process module lifecycle.
- `apps/belf-desktop/` owns only the Tauri window, four reviewed commands, and
  local bootstrap assets. It has no Node-based frontend build.
- `docs/` describes architecture, configuration, module integration, and
  release packaging.
- `scripts/verify-runtime-package.sh` rejects developer toolchains accidentally
  copied into an extracted runtime package.

The client expects `belf-sdk` as a sibling checkout because it consumes the
small `belf-module-protocol` and `belf-module-host` runtime crates:

```text
workspace/
├── belf-client/
│   └── rust-client/
└── belf-sdk/
```

## Build and test

Headless policy and lifecycle tests do not require a graphical desktop stack:

```bash
cd rust-client
cargo fmt --all -- --check
cargo clippy --workspace --all-targets -- -D warnings
cargo test --workspace
```

Building the desktop executable additionally needs the platform Tauri build
prerequisites. Enable the runtime feature explicitly:

```bash
cargo build -p belf-desktop --features desktop-runtime
```

Release installers are built in CI with `cargo tauri build`; see
[Packaging](docs/packaging.md).

## Runtime behavior

Without a valid runtime configuration the client remains useful as a
browser-only BELF WebView. With a configuration, it reads the SDK-generated
registry, opens the WebView, then supervises each compatible enabled native
module in a separate process. A missing, disabled, incompatible, timed-out, or
crashed module is reported as unavailable without preventing the WebView or
another module from starting. Native commands additionally require an
unexpired host-provisioned organization/device/permission context.

Only these commands are exposed to Web content:

- `client_info`
- `module_list`
- `module_health`
- `module_invoke`

There is no generic shell, filesystem, process, or unrestricted network
command. Navigation is limited to the configured HTTPS origin and bundled
Tauri assets; popups and downloads are denied.

## Further reading

- [Architecture](docs/architecture.md)
- [Configuration](docs/configuration.md)
- [Module integration](docs/module-integration.md)
- [Packaging](docs/packaging.md)
- `belf-sdk/docs/native-module-runtime.md` in the sibling SDK repository
