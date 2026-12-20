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
4. `ClientBridge` uses the host-provisioned organization, device, permission,
   and expiry context. It rejects a missing, expired, or mismatched context
   before dispatch and never trusts WebView content to grant native rights.
5. The bridge enforces module enablement, runtime health, command declaration,
   and payload size. Transport diagnostics are never serialized into WebView
   responses.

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

For a native request, the SaaS frontend supplies the module ID, its expected
organization ID, declared command ID, idempotency key, and JSON payload. The
client compares the expected organization with its protected authorization
context, checks the module and exact command permission, then forwards the
host-owned organization and device IDs. A WebView value is never promoted to
trusted context. The host correlates the terminal response by module,
organization, device, command name, and message ID. Events are ID-only,
idempotent, bounded, and polled independently.

Product authorization still follows `organization -> module -> permission ->
contract`. The SaaS/backend provisions the short-lived native authorization
context and remains the authority for organization membership and rights; the
desktop bridge is an additional capability and process boundary, not a
replacement authorization server.

## Failure isolation

The WebView is created before module processes start. One supervisor thread per
module performs its handshake, polls events, observes idle exits, and applies a
capped restart backoff. Per-module locks mean a slow or timed-out module cannot
block the WebView, `client_info`, or another module.

Registry compatibility failures are retained per module. Installation checks
reject disabled markers, pointer/marker identity mismatch, symlinks, traversal,
missing executables, and executable changes before launch. Startup and command
deadlines are bounded. Malformed output, wrong identity, orphan responses,
queue overflow, timeout, and crash make only that module unavailable.

`current.json`, `disabled.json`, the registry descriptor, contract, and
executable digest are rechecked while the client is running. A version switch
stops the old process before starting the verified replacement; disabling a
module stops it without deleting module data.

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
