# Native module integration

The client discovers native functionality entirely from SDK artifacts. There
is no switch statement or hard-coded module ID list in the Rust client.

## Build and activation flow

1. Create or validate a module with the `belf` SDK CLI.
2. Generate its language bindings from `contracts/module.contract.json`.
3. Publish a self-contained native executable that accepts `--stdio`. A C#
   module should use self-contained publish so endpoint computers need no .NET
   SDK or separately installed .NET runtime.
4. Package and sign the immutable version inventory.
5. Verify signature and file hashes in the installer/activation layer.
6. Place the package under `modules/<id>/versions/<version>/` and atomically
   change `current.json` only after verification.
7. Run `belf registry build`; configure the client with the generated registry.

The executable emits one `ready` health envelope, reads v1 commands from stdin,
writes only protocol frames to stdout, and sends human diagnostics to stderr.
It returns exactly one result/error per command and exits when stdin closes.

## Client checks

The host evaluates registry schema, Module Protocol v1, BELF core `1.x`, client
range, and required client capabilities. It rejects unsafe registry paths, a
disabled marker, identity mismatch, symlink, missing file, changed executable,
invalid contract identity, or undeclared command. The first process handshake
is lazy and happens after the WebView exists; the same installation checks run
again during supervision and before dispatch.

Client capability IDs must be owned by the module, for example
`employee-monitoring.system-events` and
`employee-monitoring.screen-capture`. Legacy global names such as
`native-module-stdio-v1` are rejected. A capability is projected to the WebView
inventory only while that module has completed its verified process handshake.
Modules cannot request a generic shell or filesystem bridge.

## Commands, results, and events

`module_invoke` accepts only command IDs listed by the selected module contract.
The bridge checks, in order, the trusted organization, module enablement, and
exact permission. It limits payload size, creates the protocol message ID and
timestamp, and attaches the host-owned organization and device IDs plus the
caller's idempotency ID. Results must echo the trusted organization and device
context. Protocol errors are reduced to stable client error codes before
crossing back into the WebView; paths, stderr, tokens, and raw diagnostics stay
native.

Module events contain only ID fields or ID arrays. The host deduplicates them by
message and idempotency ID, retains a bounded queue, and lets the client drain
accepted events even after the process exits. Domain data must be fetched
through the owning module's API/contract, never copied into an event.
`module_health` returns the accepted queued events alongside the current health
state; a later frontend adapter can turn the same queue into push delivery
without changing Module Protocol v1.

## Employee monitoring module

`employee-monitoring` is the first native module. During migration, equivalent
C# monitoring functions are copied from the old client and remain present in
both repositories. The module owns collection, local bounded storage, and
upload behavior; the Rust WebView client owns only discovery, lifecycle, and
the narrow protocol bridge.

This separation lets BELF run in a browser without monitoring. Organizations
that enable monitoring can require the installed client and expose that state
through normal backend module/permission checks.

## Operational states

- `ready`: the module completed its v1 handshake and can accept a command.
- `unavailable`: missing, incompatible, invalid, or not yet started.
- `unhealthy`: protocol failure or timeout terminated the session.
- `exited`: the process ended or completed client shutdown.
- disabled modules remain installed but are never spawned; disabling does not
  delete module-owned data.
