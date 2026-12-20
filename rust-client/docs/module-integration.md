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

At startup the client evaluates registry schema, protocol version, core range,
client range, and required client capabilities. It rejects unsafe registry
paths, a disabled marker, identity mismatch, symlink, missing file, changed
executable, invalid contract identity, or undeclared command.

The currently supported client capability is `native-module-stdio-v1`. New OS
capabilities must be explicit, namespaced, documented in the SDK, and added to
the client only with a reviewed implementation. Modules cannot request a
generic shell or filesystem bridge.

## Commands, results, and events

`module_invoke` accepts only command IDs listed by the selected module contract.
The bridge limits payload size, creates the protocol message ID and timestamp,
and preserves the caller's organization and idempotency IDs. Protocol errors
are reduced to stable client error codes before crossing back into the WebView;
paths, stderr, tokens, and raw diagnostics stay native.

Module events contain only ID fields or ID arrays. The host deduplicates them by
message and idempotency ID, retains a bounded queue, and lets the client drain
accepted events even after the process exits. Domain data must be fetched
through the owning module's API/contract, never copied into an event.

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
