# Client configuration

Native modules are optional. If no valid configuration is found, BELF opens at
the production service origin with an empty native module inventory.

## File format

The JSON document has three required fields and one optional native
authorization object:

```json
{
  "serviceOrigin": "https://cloud.belf.uz/",
  "registryPath": "runtime/registry.json",
  "modulesRoot": "runtime/modules",
  "nativeAuthorization": {
    "organizationId": "org_123",
    "deviceId": "device_123",
    "permissions": [
      "employee-monitoring.status",
      "employee-monitoring.capture-screenshot"
    ],
    "expiresAt": "2027-01-31T12:00:00Z"
  }
}
```

`serviceOrigin` must be an exact HTTPS origin: no credentials, wildcard host,
path, query, or fragment. Default port 443 is normalized away. Navigation may
use paths, queries, and fragments later, but its scheme, host, and effective
port must remain identical.

Relative `registryPath` and `modulesRoot` values are resolved against the
configuration file's directory and cannot contain `.` or `..` components.
Absolute paths are accepted for managed enterprise installations. Module files
are then subject to the stricter SDK installation checks at startup and while
the client is running.

`nativeAuthorization` is absent in browser-only mode. When present, it must be
provisioned by the authenticated backend or a managed installer into a file
whose OS permissions allow only the endpoint service/administrator to modify
it. Its organization and device IDs are safe opaque IDs, permissions are exact
module-namespaced IDs, and `expiresAt` is RFC 3339. Missing, expired,
mismatched, or unpermitted calls fail closed. The WebView cannot replace these
values; the organization in a command is only an expected value checked for a
match.

## Discovery order

The desktop shell searches in this order:

1. the path in `BELF_CLIENT_CONFIG`;
2. `belf-client.json` beside the executable;
3. `/etc/belf/belf-client.json` on Linux;
4. `/Library/Application Support/BELF/belf-client.json` on macOS;
5. `%PROGRAMDATA%\BELF\belf-client.json` on Windows.

An explicitly configured but unreadable file fails closed to browser-only mode;
the client does not continue searching for a less specific file.

## Installed module layout

The SDK registry points to immutable module IDs and versions. The corresponding
runtime files use this shape:

```text
runtime/modules/
└── employee-monitoring/
    ├── current.json
    ├── disabled.json                 # optional
    └── versions/
        └── 0.1.0/
            ├── module.json
            ├── contracts/module.contract.json
            └── bin/employee-monitoring[.exe]
```

`current.json`, `module.json`, the registry, and the contract must agree on the
ID and version. The executable and contract must remain under the selected
version directory without symlinks.

## Custom service origins

The checked-in desktop capability grants native bridge calls only to
`https://cloud.belf.uz/*`. A white-label build may configure another exact HTTPS
origin, but its Tauri capability must be generated with the same exact origin.
Do not use wildcard hosts to avoid producing per-deployment builds.

Never store access tokens, employee data, or signing secrets in this file. The
authorization context contains identifiers and grants only; rotate it before
expiry and protect the file with platform ACLs.
