# Client configuration

Native modules are optional. If no valid configuration is found, BELF opens at
the production service origin with an empty native module inventory.

## File format

The JSON document has exactly three fields:

```json
{
  "serviceOrigin": "https://app.belf.uz/",
  "registryPath": "runtime/registry.json",
  "modulesRoot": "runtime/modules"
}
```

`serviceOrigin` must be an exact HTTPS origin: no credentials, wildcard host,
path, query, or fragment. Default port 443 is normalized away. Navigation may
use paths, queries, and fragments later, but its scheme, host, and effective
port must remain identical.

Relative `registryPath` and `modulesRoot` values are resolved against the
configuration file's directory and cannot contain `.` or `..` components.
Absolute paths are accepted for managed enterprise installations. Module files
are then subject to the stricter SDK installation checks at every start.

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
`https://app.belf.uz/*`. A white-label build may configure another exact HTTPS
origin, but its Tauri capability must be generated with the same exact origin.
Do not use wildcard hosts to avoid producing per-deployment builds.

Never store access tokens, employee data, or signing secrets in this file.
