# Cross-platform embedded BELF client implementation plan

> Approved design: `docs/plans/2026-12-16-cross-platform-embedded-client-design.md`

**Goal:** make the Windows, Linux, and macOS packages open `cloud.belf.uz` only
inside the BELF client, with signed client-only access and the BELF application
icon, then consolidate the repository to `main`.

**Architecture:** keep the Native AOT agent and use a Photino companion on every
OS. Replace portable header interception with short-lived single-use tickets
and a narrowly scoped native message bridge. Keep ordinary frontend traffic
direct to Supabase.

## Task 1: integrate the existing cross-platform base

**Files:** the changes currently reachable from `windows-native-aot`.

1. Merge `windows-native-aot` into `codex/client-only-access` without touching
   the two untracked user files.
2. Resolve `WebDesktopShell`, project, workflow, and test conflicts by keeping
   the cross-platform agent/installer structure and the client proof code.
3. Confirm the merged tree builds before functional changes.

## Task 2: test and implement the private desktop launch channel

**Files:**

- Create `client/Services/Platform/DesktopLaunchContext.cs`
- Modify `client/UI/WebDesktopShell.cs`
- Modify `client/Desktop/Belf.Desktop.csproj`
- Modify `client/Desktop/Program.cs`
- Modify `client/tests/BelfProctor.UnitTests/WebDesktopShellTests.cs`

1. Add failing tests for a versioned stdin launch context, invalid/missing
   fields, absolute companion/icon paths, and no browser fallback.
2. Implement the Base64 line protocol and redirected-stdin child launch.
3. Make companion failures produce a BELF error instead of starting an external
   application.
4. Link only the required shared client-access sources into the desktop project.

## Task 3: test and implement native ticket issuance and the Photino bridge

**Files:**

- Create `client/Services/Platform/ClientAccessTicketClient.cs`
- Create `client/Services/Platform/PhotinoBridgeProtocol.cs`
- Modify `client/Services/Platform/ClientAccessProof.cs`
- Modify `client/Desktop/Program.cs`
- Create `client/tests/BelfProctor.UnitTests/ClientAccessTicketClientTests.cs`
- Create `client/tests/BelfProctor.UnitTests/PhotinoBridgeProtocolTests.cs`

1. Add failing tests for signed ticket requests, response validation, bridge
   secret matching, request ids, and rejection of every unknown message.
2. Request the initial ticket before loading the production origin.
3. Register the exact Photino web-message handler needed for renewal and send
   only structured ticket responses.
4. Keep the key out of argv, environment variables, URLs, exceptions, and logs.

## Task 4: test and implement ticket endpoints in belf-saas

**Files in `/home/aledon/Projects/belf-saas`:**

- Modify `backend/src/routes/clientAccess.ts`
- Modify `backend/src/services/clientAccessSession.ts`
- Modify `backend/src/__tests__/clientAccessRoutes.test.ts`
- Modify `backend/src/__tests__/clientAccessServices.test.ts`

1. Add failing tests for issuance, invalid proof, ticket expiry/tampering, exact
   audience and type, one-time redemption, and replay rejection.
2. Add a 30-second client-ticket token type with a random redemption nonce.
3. Add signed `POST /ticket` and public `POST /ticket-bootstrap` routes.
4. Reuse `consumeClientAccessNonce` for both proof and redemption nonces so no
   new production table or migration is needed.
5. Retain signed `/bootstrap` and `/refresh` compatibility while rejecting all
   unsigned requests.

## Task 5: test and implement the frontend ticket bridge

**Files in `/home/aledon/Projects/belf-saas`:**

- Modify `frontend/src/clientAccess.js`
- Modify `frontend/src/clientAccess.test.js`
- Modify `frontend/src/supabaseAuth.js` if dependency injection is needed

1. Add failing tests for initial fragment exchange, immediate fragment cleanup,
   bridge-secret persistence per BELF origin, native renewal, timeout, malformed
   messages, and ordinary-browser denial.
2. Exchange launch tickets before the first channel status request.
3. Implement Photino `window.external.sendMessage` /
   `window.external.receiveMessage` renewal with request correlation.
4. Preserve the existing direct Supabase Auth and data path.

## Task 6: remove SaaS antivirus presentation

**Files in `/home/aledon/Projects/belf-saas`:**

- Modify `frontend/src/pages/DocumentsAdminPage.jsx`
- Modify `frontend/src/pages/files/FilesPage.jsx`
- Modify `frontend/src/pages/files/LocalUploadDialog.jsx`
- Modify `frontend/src/pages/management/AuditSystemPages.jsx`
- Add or update the closest frontend tests

Remove server-scanner status and antivirus-unavailable wording without changing
the file APIs or the future native antivirus module boundary.

## Task 7: wire the icon and runtime prerequisites

**Files:**

- Modify `client/Desktop/Belf.Desktop.csproj`
- Modify `client/Desktop/Program.cs`
- Modify `client/scripts/build-client.ps1`
- Modify `client/scripts/package-linux.sh`
- Modify `client/scripts/package-macos.sh`
- Modify `client/nsis/setup.nsi`

1. Add tests/static package assertions before changing scripts.
2. Set the Photino icon with an absolute platform-appropriate asset path.
3. Keep Windows ICO, Linux SVG/desktop metadata, and macOS ICNS/Info.plist in
   every package.
4. Make the installers fail clearly when their native WebView prerequisite
   cannot be satisfied.

## Task 8: add runtime smoke coverage

**Files:**

- Modify `client/Desktop/Program.cs`
- Modify `.github/workflows/ci.yml`
- Add the smallest required smoke-test helper/test files

1. Add a deterministic `--smoke-test` mode that starts the real native WebView,
   receives a page-ready message, closes itself, and never accesses production.
2. Run it with WebView2 on Windows, Xvfb/WebKitGTK on Linux, and WKWebView on
   macOS when the runner supplies a GUI session.
3. Keep publish and installer checks for win-x64, linux-x64, linux-arm64,
   osx-x64, and osx-arm64.

## Task 9: verify production-origin behaviour

1. Run all client unit, integration, and system tests.
2. Run all SaaS frontend/backend tests, lint, build, and policy checks.
3. Publish every RID and inspect installer contents.
4. Launch the Linux package against `https://cloud.belf.uz`, confirm the BELF
   window appears with the correct icon, and confirm no external browser is
   created. Do not alter production account data during this smoke check.

## Task 10: merge and clean branches

1. Commit the verified client and SaaS changes in their existing feature
   branches and push them.
2. Update `main` with the verified client integration and push it.
3. Verify the final `main` CI checks.
4. Close superseded PRs and delete every remote client branch except `main`.
5. Delete every local client branch except `main` only after ancestry checks.
6. Re-run `git status`, `git branch -a`, and `git ls-remote --heads origin` and
   confirm the two untracked user files still exist unchanged.
