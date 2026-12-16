# BELF embedded client on every supported OS

Date: 2026-12-16
Status: approved

## Goal

Ship one BELF desktop experience from `main` on Windows, Linux, and macOS. The
workspace must always open inside the BELF application. It must never fall back
to the user's default browser. The existing direct frontend-to-Supabase data
path remains unchanged.

## Current diagnosis

- `main` is still the Windows/WPF implementation.
- The cross-platform Native AOT agent, Photino desktop companion, installers,
  and CI matrix exist only on `windows-native-aot` (PR #2).
- That branch calls `OpenSystemBrowser` whenever the companion is missing or
  exits, which explains the external-browser behaviour.
- The signed client-access implementation exists on `codex/client-only-access`,
  but it relies on WebView2 request interception and therefore only works on
  Windows.
- CI builds and packages every RID but does not currently prove that a native
  WebView can start.

## Supported embedded controls

The client uses the native control supplied by each operating system through
Photino:

- Windows: Edge WebView2;
- Linux: WebKitGTK;
- macOS: WKWebView.

`BELF.Client` remains the cross-platform Native AOT endpoint agent.
`BELF.Desktop` owns the interactive Photino window. Closing the window does not
stop the background endpoint agent.

## Client-only access flow

Photino does not offer a portable API for adding arbitrary HTTP headers to
WebView requests. The native agent therefore proves device identity to the
Worker and receives a short-lived, single-use launch ticket.

1. `BELF.Client` starts `BELF.Desktop` with redirected standard input.
2. The launch context (origin, client id, device key) is written through that
   pipe. Secrets never appear in a URL, command line, environment variable, or
   log entry.
3. `BELF.Desktop` creates the existing HMAC proof and posts it to
   `/api/client-access/ticket`.
4. The Worker validates the registered device, timestamp, signature, and proof
   nonce, then returns a signed ticket valid for at most 30 seconds. The ticket
   contains a separate random redemption nonce.
5. The initial ticket and a random in-memory bridge secret are put in the URL
   fragment. Fragments are not transmitted in the HTTP request.
6. The trusted BELF frontend exchanges the ticket at
   `/api/client-access/ticket-bootstrap`. The Worker validates it, consumes the
   redemption nonce through the existing one-time nonce RPC, and sets the
   existing secure HttpOnly client-channel cookie.
7. The frontend immediately removes the fragment and keeps the bridge secret
   only in BELF-origin session storage.
8. Before channel expiry, the frontend requests another ticket through the
   allow-listed Photino message bridge. Native code accepts only the exact
   refresh message carrying the bridge secret; it does not expose a generic
   native-method bridge.
9. Supabase Auth and ordinary application data continue to travel directly
   between the frontend and Supabase. Only bootstrap, refresh, binding, and
   browser-test control traffic uses the Worker.

The existing signed `/bootstrap` and `/refresh` endpoints remain temporarily
compatible with already deployed Windows clients, but the new companion uses
the ticket flow on every OS.

## Window and navigation policy

- Remove `OpenSystemBrowser` and every system-browser fallback.
- Resolve the companion and icon paths absolutely.
- Disable developer tools, context menus, browser permissions, notifications,
  filesystem access, and certificate-error bypass.
- Do not execute arbitrary messages received from the web content.
- A missing WebView runtime is an installation/preflight error with an
  actionable BELF error screen, not a reason to open another browser.
- Installers declare or install the required WebView runtime for their OS.

## Application icon

`client/assets/BelfProgramIcon.svg` is the source asset. The existing ICO is
used for Windows executables and NSIS. Linux installs the SVG under the hicolor
theme and the Photino window receives an absolute icon path. macOS packages an
ICNS in both app bundles and declares it in `Info.plist`.

## SaaS presentation

Antivirus status and antivirus-unavailable wording are removed from the SaaS
frontend. Antivirus remains a future native client module chosen by the
customer; the SaaS UI must not imply a server-side scanner is active.

## Verification

- Unit tests cover launch-context parsing, HMAC/ticket requests, bridge message
  validation, origin restrictions, and the absence of browser fallback.
- Backend tests cover ticket issuance, expiry, tampering, replay, and cookie
  exchange.
- Frontend tests cover fragment cleanup, ticket exchange, native refresh, and
  ordinary-browser denial.
- CI publishes all five RIDs and runs a desktop WebView smoke mode on the
  matching Windows, Linux, and macOS runners where a GUI session is available.
- A Linux production-origin launch is exercised manually without logging in or
  changing production data.

## Git integration and cleanup

The integration branch combines `windows-native-aot` and
`codex/client-only-access`. After all local and CI checks pass, it is merged into
`main` and pushed. PR #1 is redundant, PR #2 is superseded by the integrated
result, and all local and remote branches except `main` are removed. Untracked
user files `Directory.Build.props` and `belf.repository.json` are preserved.
