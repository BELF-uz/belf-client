use std::sync::mpsc::{self, Receiver, SyncSender};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant};

use belf_client_core::{
    AuthorizationContext, BridgeErrorCode, BridgeRequest, ClientBridge, ModuleDefinition,
    ModuleInvocation, ModuleManager, ModuleTransport, ModuleTransportError,
};
use belf_module_protocol::{MessageKind, ProtocolEnvelope};
use chrono::{TimeZone, Utc};
use serde_json::{Value, json};

#[derive(Clone)]
struct FakeTransport {
    calls: Arc<Mutex<Vec<ModuleInvocation>>>,
    failure: Option<String>,
}

impl ModuleTransport for FakeTransport {
    fn invoke(&self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        self.calls.lock().unwrap().push(invocation.clone());
        if let Some(diagnostic) = &self.failure {
            Err(ModuleTransportError::new(diagnostic.clone()))
        } else {
            Ok(json!({ "accepted": true }))
        }
    }
}

struct BlockingTransport {
    started: SyncSender<()>,
    release: Mutex<Receiver<()>>,
}

struct EventTransport {
    events: Mutex<Vec<ProtocolEnvelope>>,
}

impl ModuleTransport for EventTransport {
    fn invoke(&self, _invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        Ok(json!({ "accepted": true }))
    }

    fn poll_events(&self, _module_id: &str) -> Result<Vec<ProtocolEnvelope>, ModuleTransportError> {
        Ok(std::mem::take(&mut *self.events.lock().unwrap()))
    }
}

impl ModuleTransport for BlockingTransport {
    fn invoke(&self, _invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        self.started.send(()).unwrap();
        self.release.lock().unwrap().recv().unwrap();
        Ok(json!({ "accepted": true }))
    }
}

fn bridge(
    payload_limit: usize,
    failure: Option<&str>,
) -> (ClientBridge, Arc<Mutex<Vec<ModuleInvocation>>>) {
    bridge_with_authorization(
        payload_limit,
        failure,
        Some(authorization(["employee-monitoring.status"])),
    )
}

fn bridge_with_authorization(
    payload_limit: usize,
    failure: Option<&str>,
    authorization: Option<AuthorizationContext>,
) -> (ClientBridge, Arc<Mutex<Vec<ModuleInvocation>>>) {
    let calls = Arc::new(Mutex::new(Vec::new()));
    let transport = FakeTransport {
        calls: Arc::clone(&calls),
        failure: failure.map(str::to_owned),
    };
    let modules = vec![
        ModuleDefinition::new(
            "employee-monitoring",
            "1.0.0",
            true,
            ["employee-monitoring.status"],
        )
        .unwrap(),
        ModuleDefinition::new("calendar", "1.2.0", false, ["calendar.refresh"]).unwrap(),
    ];
    let manager = ModuleManager::new(modules, Box::new(transport)).unwrap();
    (
        ClientBridge::new(
            "0.1.0",
            "https://cloud.belf.uz/",
            manager,
            payload_limit,
            authorization,
        )
        .unwrap(),
        calls,
    )
}

fn authorization<const N: usize>(permissions: [&str; N]) -> AuthorizationContext {
    AuthorizationContext::new(
        "org_123",
        "device_123",
        permissions,
        Utc.with_ymd_and_hms(2099, 1, 1, 0, 0, 0).unwrap(),
    )
    .unwrap()
}

fn invoke(module_id: &str, command: &str, payload: Value) -> BridgeRequest {
    BridgeRequest::ModuleInvoke {
        module_id: module_id.to_owned(),
        organization_id: "org_123".to_owned(),
        command: command.to_owned(),
        idempotency_key: "idem_123".to_owned(),
        payload,
    }
}

#[test]
fn lists_registry_driven_modules_without_a_hard_coded_name_table() {
    let (bridge, _) = bridge(1024, None);

    let response = bridge.handle(BridgeRequest::ModuleList);

    assert!(response.is_ok());
    assert_eq!(
        response.data().unwrap(),
        &json!({
            "modules": [
                { "id": "calendar", "version": "1.2.0", "enabled": false },
                { "id": "employee-monitoring", "version": "1.0.0", "enabled": true }
            ]
        })
    );
}

#[test]
fn client_info_returns_the_validated_service_origin() {
    let (bridge, _) = bridge(1024, None);

    let response = bridge.handle(BridgeRequest::ClientInfo);

    assert_eq!(
        response.data().unwrap(),
        &json!({
            "version": "0.1.0",
            "protocolVersion": 1,
            "serviceOrigin": "https://cloud.belf.uz/"
        })
    );
}

#[test]
fn invokes_only_declared_commands_on_enabled_modules() {
    let (bridge, calls) = bridge_with_authorization(
        1024,
        None,
        Some(authorization([
            "employee-monitoring.status",
            "employee-monitoring.erase-disk",
        ])),
    );

    let success = bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({ "employeeId": "employee_42" }),
    ));
    assert!(success.is_ok());
    assert_eq!(calls.lock().unwrap().len(), 1);
    assert_eq!(calls.lock().unwrap()[0].organization_id, "org_123");
    assert_eq!(calls.lock().unwrap()[0].device_id, "device_123");

    let undeclared = bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.erase-disk",
        json!({}),
    ));
    assert_eq!(
        undeclared.error().unwrap().code,
        BridgeErrorCode::CommandNotDeclared
    );

    let disabled = bridge.handle(invoke("calendar", "calendar.refresh", json!({})));
    assert_eq!(
        disabled.error().unwrap().code,
        BridgeErrorCode::ModuleDisabled
    );
    assert_eq!(calls.lock().unwrap().len(), 1);
}

#[test]
fn denies_missing_expired_mismatched_and_unpermitted_authorization_contexts() {
    let (missing, missing_calls) = bridge_with_authorization(1024, None, None);
    let missing_response = missing.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({}),
    ));
    assert_eq!(
        missing_response.error().unwrap().code,
        BridgeErrorCode::AuthorizationRequired
    );
    assert!(missing_calls.lock().unwrap().is_empty());

    let expired = AuthorizationContext::new(
        "org_123",
        "device_123",
        ["employee-monitoring.status"],
        Utc.with_ymd_and_hms(2020, 1, 1, 0, 0, 0).unwrap(),
    )
    .unwrap();
    let (expired_bridge, expired_calls) = bridge_with_authorization(1024, None, Some(expired));
    let expired_response = expired_bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({}),
    ));
    assert_eq!(
        expired_response.error().unwrap().code,
        BridgeErrorCode::AuthorizationExpired
    );
    assert!(expired_calls.lock().unwrap().is_empty());

    let (mismatched, mismatch_calls) = bridge(1024, None);
    let mismatch_response = mismatched.handle(BridgeRequest::ModuleInvoke {
        module_id: "employee-monitoring".to_owned(),
        organization_id: "another_org".to_owned(),
        command: "employee-monitoring.status".to_owned(),
        idempotency_key: "idem_mismatch".to_owned(),
        payload: json!({}),
    });
    assert_eq!(
        mismatch_response.error().unwrap().code,
        BridgeErrorCode::OrganizationMismatch
    );
    assert!(mismatch_calls.lock().unwrap().is_empty());

    let (denied, denied_calls) = bridge_with_authorization(
        1024,
        None,
        Some(authorization(["employee-monitoring.capture-screenshot"])),
    );
    let denied_response = denied.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({}),
    ));
    assert_eq!(
        denied_response.error().unwrap().code,
        BridgeErrorCode::PermissionDenied
    );
    assert!(denied_calls.lock().unwrap().is_empty());
}

#[test]
fn rejects_oversized_payloads_before_transport() {
    let (bridge, calls) = bridge(32, None);

    let response = bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({ "value": "x".repeat(128) }),
    ));

    assert_eq!(
        response.error().unwrap().code,
        BridgeErrorCode::PayloadTooLarge
    );
    assert!(calls.lock().unwrap().is_empty());
}

#[test]
fn transport_diagnostics_are_never_exposed_to_the_webview() {
    let secret = "token=super-secret /home/employee/private.db";
    let (bridge, _) = bridge(1024, Some(secret));

    let response = bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({}),
    ));
    let serialized = serde_json::to_string(&response).unwrap();

    assert_eq!(
        response.error().unwrap().code,
        BridgeErrorCode::ModuleFailure
    );
    assert!(!serialized.contains(secret));
    assert!(!serialized.contains("super-secret"));
    assert!(!serialized.contains("private.db"));
}

#[test]
fn a_blocked_module_call_does_not_block_client_info() {
    let (started_tx, started_rx) = mpsc::sync_channel(1);
    let (release_tx, release_rx) = mpsc::sync_channel(1);
    let manager = ModuleManager::new(
        [ModuleDefinition::new(
            "employee-monitoring",
            "1.0.0",
            true,
            ["employee-monitoring.status"],
        )
        .unwrap()],
        Box::new(BlockingTransport {
            started: started_tx,
            release: Mutex::new(release_rx),
        }),
    )
    .unwrap();
    let bridge = Arc::new(
        ClientBridge::new(
            "0.1.0",
            "https://cloud.belf.uz/",
            manager,
            1024,
            Some(authorization(["employee-monitoring.status"])),
        )
        .unwrap(),
    );
    let invoking_bridge = Arc::clone(&bridge);
    let invocation = thread::spawn(move || {
        invoking_bridge.handle(invoke(
            "employee-monitoring",
            "employee-monitoring.status",
            json!({}),
        ))
    });
    started_rx.recv_timeout(Duration::from_secs(1)).unwrap();

    let started = Instant::now();
    let info = bridge.handle(BridgeRequest::ClientInfo);
    assert!(info.is_ok());
    assert!(
        started.elapsed() < Duration::from_millis(50),
        "client metadata was blocked by a module invocation"
    );

    release_tx.send(()).unwrap();
    assert!(invocation.join().unwrap().is_ok());
}

#[test]
fn module_health_exposes_only_events_for_the_authorized_device_context() {
    let event = |organization_id: &str, device_id: &str, observation_id: &str| ProtocolEnvelope {
        protocol_version: 1,
        message_id: format!("event_{observation_id}"),
        module_id: "employee-monitoring".to_owned(),
        organization_id: Some(organization_id.to_owned()),
        device_id: Some(device_id.to_owned()),
        kind: MessageKind::Event,
        name: "employee-monitoring.observation-available".to_owned(),
        timestamp: "2026-12-20T12:00:00Z".to_owned(),
        idempotency_key: Some(format!("idem_{observation_id}")),
        payload: json!({ "observationId": observation_id }),
    };
    let manager = ModuleManager::new(
        [ModuleDefinition::new(
            "employee-monitoring",
            "1.0.0",
            true,
            ["employee-monitoring.status"],
        )
        .unwrap()],
        Box::new(EventTransport {
            events: Mutex::new(vec![
                event("org_123", "device_123", "observation_allowed"),
                event("org_other", "device_123", "observation_wrong_org"),
                event("org_123", "device_other", "observation_wrong_device"),
            ]),
        }),
    )
    .unwrap();
    let bridge = ClientBridge::new(
        "0.1.0",
        "https://cloud.belf.uz/",
        manager,
        1024,
        Some(authorization(["employee-monitoring.status"])),
    )
    .unwrap();

    let response = bridge.handle(BridgeRequest::ModuleHealth {
        module_id: "employee-monitoring".to_owned(),
    });
    let events = response.data().unwrap()["events"].as_array().unwrap();

    assert_eq!(events.len(), 1);
    assert_eq!(
        events[0]["payload"],
        json!({ "observationId": "observation_allowed" })
    );
}
