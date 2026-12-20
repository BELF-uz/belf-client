use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::{Arc, Mutex};

use belf_client_core::{
    BridgeRequest, BridgeResponse, ClientBridge, ModuleInvocation, ModuleManager, ModuleTransport,
    ModuleTransportError, NavigationPolicy,
};
use serde::Deserialize;
use serde_json::Value;
use tauri::webview::{NewWindowResponse, WebviewWindowBuilder};
use tauri::{State, WebviewUrl};

const SERVICE_ORIGIN: &str = "https://app.belf.uz/";
const BRIDGE_PAYLOAD_LIMIT: usize = 256 * 1024;

struct UnavailableTransport;

impl ModuleTransport for UnavailableTransport {
    fn invoke(&mut self, _invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        Err(ModuleTransportError::new(
            "module runtime is not initialized",
        ))
    }
}

struct ShellState {
    bridge: Arc<Mutex<ClientBridge>>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct ModuleInvokeInput {
    module_id: String,
    organization_id: String,
    command: String,
    idempotency_key: String,
    payload: Value,
}

#[tauri::command]
async fn client_info(state: State<'_, ShellState>) -> BridgeResponse {
    dispatch(&state, BridgeRequest::ClientInfo).await
}

#[tauri::command]
async fn module_list(state: State<'_, ShellState>) -> BridgeResponse {
    dispatch(&state, BridgeRequest::ModuleList).await
}

#[tauri::command]
async fn module_health(module_id: String, state: State<'_, ShellState>) -> BridgeResponse {
    dispatch(&state, BridgeRequest::ModuleHealth { module_id }).await
}

#[tauri::command]
async fn module_invoke(request: ModuleInvokeInput, state: State<'_, ShellState>) -> BridgeResponse {
    dispatch(
        &state,
        BridgeRequest::ModuleInvoke {
            module_id: request.module_id,
            organization_id: request.organization_id,
            command: request.command,
            idempotency_key: request.idempotency_key,
            payload: request.payload,
        },
    )
    .await
}

async fn dispatch(state: &State<'_, ShellState>, request: BridgeRequest) -> BridgeResponse {
    let bridge = Arc::clone(&state.bridge);
    tauri::async_runtime::spawn_blocking(move || {
        catch_unwind(AssertUnwindSafe(|| {
            let mut bridge = bridge
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            bridge.handle(request)
        }))
        .unwrap_or_else(|_| BridgeResponse::internal_failure())
    })
    .await
    .unwrap_or_else(|_| BridgeResponse::internal_failure())
}

fn build_bridge() -> ClientBridge {
    let modules = ModuleManager::new(Vec::new(), Box::new(UnavailableTransport))
        .expect("empty module inventory is valid");
    ClientBridge::new(
        env!("CARGO_PKG_VERSION"),
        SERVICE_ORIGIN,
        modules,
        BRIDGE_PAYLOAD_LIMIT,
    )
    .expect("compiled client settings are valid")
}

fn main() {
    let navigation = NavigationPolicy::new(SERVICE_ORIGIN).expect("compiled origin is valid");
    let bridge = Arc::new(Mutex::new(build_bridge()));
    let shutdown_bridge = Arc::clone(&bridge);

    let app = tauri::Builder::default()
        .manage(ShellState { bridge })
        .setup(move |app| {
            let policy = navigation.clone();
            WebviewWindowBuilder::new(app, "main", WebviewUrl::App("index.html".into()))
                .title("BELF")
                .inner_size(1280.0, 800.0)
                .min_inner_size(960.0, 640.0)
                .devtools(cfg!(debug_assertions))
                .zoom_hotkeys_enabled(false)
                .on_navigation(move |url| policy.allows(url.as_str()))
                .on_new_window(|_, _| NewWindowResponse::Deny)
                .on_download(|_, _| false)
                .build()?;
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            client_info,
            module_list,
            module_health,
            module_invoke
        ])
        .build(tauri::generate_context!("src-tauri/tauri.conf.json"))
        .expect("failed to initialize the BELF desktop application");

    app.run(move |_handle, event| {
        if matches!(event, tauri::RunEvent::Exit) {
            let mut bridge = shutdown_bridge
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            bridge.shutdown();
        }
    });
}
