use std::sync::{Arc, Mutex};

use belf_client_core::{
    BridgeErrorCode, BridgeRequest, ClientBridge, ModuleDefinition, ModuleInvocation,
    ModuleManager, ModuleTransport, ModuleTransportError,
};
use serde_json::{Value, json};

#[derive(Clone)]
struct FakeTransport {
    calls: Arc<Mutex<Vec<ModuleInvocation>>>,
    failure: Option<String>,
}

impl ModuleTransport for FakeTransport {
    fn invoke(&mut self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        self.calls.lock().unwrap().push(invocation.clone());
        if let Some(diagnostic) = &self.failure {
            Err(ModuleTransportError::new(diagnostic.clone()))
        } else {
            Ok(json!({ "accepted": true }))
        }
    }
}

fn bridge(
    payload_limit: usize,
    failure: Option<&str>,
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
        ClientBridge::new("0.1.0", "https://app.belf.uz/", manager, payload_limit).unwrap(),
        calls,
    )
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
    let (mut bridge, _) = bridge(1024, None);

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
    let (mut bridge, _) = bridge(1024, None);

    let response = bridge.handle(BridgeRequest::ClientInfo);

    assert_eq!(
        response.data().unwrap(),
        &json!({
            "version": "0.1.0",
            "protocolVersion": 1,
            "serviceOrigin": "https://app.belf.uz/"
        })
    );
}

#[test]
fn invokes_only_declared_commands_on_enabled_modules() {
    let (mut bridge, calls) = bridge(1024, None);

    let success = bridge.handle(invoke(
        "employee-monitoring",
        "employee-monitoring.status",
        json!({ "employeeId": "employee_42" }),
    ));
    assert!(success.is_ok());
    assert_eq!(calls.lock().unwrap().len(), 1);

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
fn rejects_oversized_payloads_before_transport() {
    let (mut bridge, calls) = bridge(32, None);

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
    let (mut bridge, _) = bridge(1024, Some(secret));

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
