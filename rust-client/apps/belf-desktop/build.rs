const COMMANDS: &[&str] = &[
    "client_info",
    "module_list",
    "module_health",
    "module_invoke",
];

fn main() {
    println!("cargo:rerun-if-env-changed=CARGO_FEATURE_DESKTOP_RUNTIME");
    if std::env::var_os("CARGO_FEATURE_DESKTOP_RUNTIME").is_none() {
        return;
    }
    let attributes = tauri_build::Attributes::new()
        .app_manifest(tauri_build::AppManifest::new().commands(COMMANDS));
    tauri_build::try_build(attributes).expect("failed to prepare the BELF desktop application");
}
