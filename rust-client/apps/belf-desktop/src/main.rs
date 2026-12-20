use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::PathBuf;
use std::sync::Arc;
use std::time::Duration;

use belf_client_core::{
    AuthorizationContext, BridgeRequest, BridgeResponse, ClientBridge, ClientConfig, HostLimits,
    ModuleInvocation, ModuleManager, ModuleTransport, ModuleTransportError, NavigationPolicy,
};
use serde::Deserialize;
use serde_json::Value;
use tauri::webview::{NewWindowResponse, WebviewWindowBuilder};
use tauri::{State, WebviewUrl};

const SERVICE_ORIGIN: &str = "https://cloud.belf.uz/";
const BELF_CORE_VERSION: &str = "1.0.0";
const BRIDGE_PAYLOAD_LIMIT: usize = 256 * 1024;

struct UnavailableTransport;

impl ModuleTransport for UnavailableTransport {
    fn invoke(&self, _invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        Err(ModuleTransportError::new(
            "module runtime is not initialized",
        ))
    }

    fn health(&self, _module_id: &str) -> belf_client_core::ModuleRuntimeHealth {
        belf_client_core::ModuleRuntimeHealth::Unavailable
    }
}

struct ShellState {
    bridge: Arc<ClientBridge>,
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
async fn client_info(state: State<'_, ShellState>) -> Result<BridgeResponse, String> {
    Ok(dispatch(&state, BridgeRequest::ClientInfo).await)
}

#[tauri::command]
async fn module_list(state: State<'_, ShellState>) -> Result<BridgeResponse, String> {
    Ok(dispatch(&state, BridgeRequest::ModuleList).await)
}

#[tauri::command]
async fn module_health(
    module_id: String,
    state: State<'_, ShellState>,
) -> Result<BridgeResponse, String> {
    Ok(dispatch(&state, BridgeRequest::ModuleHealth { module_id }).await)
}

#[tauri::command]
async fn module_invoke(
    request: ModuleInvokeInput,
    state: State<'_, ShellState>,
) -> Result<BridgeResponse, String> {
    Ok(dispatch(
        &state,
        BridgeRequest::ModuleInvoke {
            module_id: request.module_id,
            organization_id: request.organization_id,
            command: request.command,
            idempotency_key: request.idempotency_key,
            payload: request.payload,
        },
    )
    .await)
}

async fn dispatch(state: &State<'_, ShellState>, request: BridgeRequest) -> BridgeResponse {
    let bridge = Arc::clone(&state.bridge);
    tauri::async_runtime::spawn_blocking(move || {
        catch_unwind(AssertUnwindSafe(|| bridge.handle(request)))
            .unwrap_or_else(|_| BridgeResponse::internal_failure())
    })
    .await
    .unwrap_or_else(|_| BridgeResponse::internal_failure())
}

fn empty_manager() -> ModuleManager {
    ModuleManager::new(Vec::new(), Box::new(UnavailableTransport))
        .expect("empty module inventory is valid")
}

fn runtime_config_path() -> Option<PathBuf> {
    if let Some(configured) = std::env::var_os("BELF_CLIENT_CONFIG") {
        return Some(PathBuf::from(configured));
    }
    if let Ok(executable) = std::env::current_exe()
        && let Some(directory) = executable.parent()
    {
        let adjacent = directory.join("belf-client.json");
        if adjacent.is_file() {
            return Some(adjacent);
        }
    }
    #[cfg(target_os = "linux")]
    {
        let system = PathBuf::from("/etc/belf/belf-client.json");
        if system.is_file() {
            return Some(system);
        }
    }
    #[cfg(target_os = "macos")]
    {
        let system = PathBuf::from("/Library/Application Support/BELF/belf-client.json");
        if system.is_file() {
            return Some(system);
        }
    }
    #[cfg(windows)]
    if let Some(program_data) = std::env::var_os("PROGRAMDATA") {
        let system = PathBuf::from(program_data).join("BELF/belf-client.json");
        if system.is_file() {
            return Some(system);
        }
    }
    None
}

fn build_runtime() -> (String, ModuleManager, Option<AuthorizationContext>) {
    let Some(path) = runtime_config_path() else {
        return (SERVICE_ORIGIN.to_owned(), empty_manager(), None);
    };
    let Ok(config) = ClientConfig::load(path) else {
        return (SERVICE_ORIGIN.to_owned(), empty_manager(), None);
    };
    let origin = config.service_origin().to_owned();
    let authorization = config.authorization().cloned();
    let manager = ModuleManager::start_enabled(
        config.registry_path(),
        config.modules_root(),
        BELF_CORE_VERSION,
        env!("CARGO_PKG_VERSION"),
        HostLimits::default(),
    )
    .unwrap_or_else(|_| empty_manager());
    (origin, manager, authorization)
}

fn build_bridge(
    service_origin: &str,
    modules: ModuleManager,
    authorization: Option<AuthorizationContext>,
) -> ClientBridge {
    ClientBridge::new(
        env!("CARGO_PKG_VERSION"),
        service_origin,
        modules,
        BRIDGE_PAYLOAD_LIMIT,
        authorization,
    )
    .expect("compiled client settings are valid")
}

fn run_self_test() {
    let policy = NavigationPolicy::new(SERVICE_ORIGIN).expect("compiled origin must be valid");
    assert!(policy.allows(SERVICE_ORIGIN));
    assert!(!policy.allows("blob:https://cloud.belf.uz/native-bridge"));
    println!("belf-desktop:self-test:ok");
}

fn main() {
    if std::env::args_os().any(|argument| argument == "--self-test") {
        run_self_test();
        return;
    }

    let (service_origin, modules, authorization) = build_runtime();
    let navigation =
        NavigationPolicy::new(&service_origin).expect("runtime origin was already validated");
    let bridge = Arc::new(build_bridge(&service_origin, modules, authorization));
    let shutdown_bridge = Arc::clone(&bridge);
    let supervisor_bridge = Arc::clone(&bridge);

    let app = tauri::Builder::default()
        .manage(ShellState {
            bridge: Arc::clone(&bridge),
        })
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
            for module_id in supervisor_bridge.module_ids() {
                let bridge = Arc::clone(&supervisor_bridge);
                std::thread::spawn(move || {
                    while !bridge.is_shutting_down() {
                        bridge.supervise_module(&module_id);
                        std::thread::sleep(Duration::from_millis(250));
                    }
                });
            }
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            client_info,
            module_list,
            module_health,
            module_invoke
        ])
        .build(tauri::generate_context!())
        .expect("failed to initialize the BELF desktop application");

    app.run(move |_handle, event| {
        if matches!(event, tauri::RunEvent::Exit) {
            shutdown_bridge.shutdown();
        }
    });
}
