# Rust client architecture

The Rust client is intentionally a thin desktop host. BELF remains usable in a
normal browser; native employee-monitoring features appear only when their SDK
module is installed, enabled, compatible, and healthy.

## Components and trust boundaries

The headless `belf-client-core` crate owns all security decisions that can be
tested without a GUI:

1. `ClientConfig` accepts one exact HTTPS service origin and safe runtime paths.
2. `NavigationPolicy` admits only that origin and Tauri's exact bundled-asset
   origins. Credentials, foreign ports, lookalike hosts, `file:`, `data:`, and
   `javascript:` URLs are rejected.
3. `ModuleManager` loads the SDK registry with no hard-coded module IDs,
   checks core/client/protocol compatibility, resolves the active installation,
   loads declared command IDs, and supervises one process per module.
4. `ClientBridge` enforces module enablement, runtime health, command
   declaration, and payload size before dispatch. Transport diagnostics are
   never serialized into WebView responses.

The `belf-desktop` crate owns the operating-system window. Its local bootstrap
asks `client_info` for the already validated service origin and performs one
top-level navigation. The window rejects popups, downloads, and any subsequent
foreign navigation. Its capability manifest grants exactly four commands and
contains no shell, filesystem, process, opener, or HTTP plugin permission.

Native modules are separate executables connected through Module Protocol v1
over bounded newline-delimited JSON on stdin/stdout. They may be implemented in
C#, Rust, Go, or another language; the client never loads language-specific
code into its own process.

## Request flow

For a native request, the SaaS frontend supplies the module ID, organization
ID, declared command ID, idempotency key, and JSON payload. The client checks
the installed inventory and forwards a protocol envelope to that module only.
It correlates the terminal response by module, organization, command name, and
message ID. Events are ID-only, idempotent, bounded, and polled independently.

Product authorization still follows `organization -> module -> permission ->
contract`. The SaaS/backend is the authority for organization membership and
rights; the desktop bridge is an additional capability and process boundary,
not a replacement authorization server.

## Failure isolation

Registry compatibility failures are retained per module. Installation checks
reject disabled markers, pointer/marker identity mismatch, symlinks, traversal,
missing executables, and executable changes before launch. Startup and command
deadlines are bounded. Malformed output, wrong identity, orphan responses,
queue overflow, timeout, and crash make only that module unavailable.

The shell falls back to an empty native inventory if the whole runtime registry
cannot be read. The WebView therefore still opens and the browser product still
works. Shutdown closes stdin, waits for the grace period, then terminates the
module process tree if necessary.

## Compatibility and evolution

The v1 protocol is the stable cross-language boundary. Registry schema,
protocol version, core semver, client semver, and required client capabilities
are evaluated separately. A future concurrent or streaming protocol should be
a new negotiated version rather than a silent change to v1's serial command
semantics.

The existing C# client is retained during migration. Monitoring code is copied,
not removed, into `belf-employee-monitoring`; rollout can compare behavior and
roll back without reconstructing the old client.
