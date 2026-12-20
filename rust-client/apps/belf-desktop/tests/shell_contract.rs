use std::collections::BTreeSet;
use std::fs;
use std::path::{Path, PathBuf};

use serde_json::Value;

fn app_root() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .expect("src-tauri has an application parent")
        .to_path_buf()
}

fn read(relative: impl AsRef<Path>) -> String {
    let path = app_root().join(relative);
    fs::read_to_string(&path).unwrap_or_else(|error| panic!("{}: {error}", path.display()))
}

fn json(relative: impl AsRef<Path>) -> Value {
    let text = read(relative);
    serde_json::from_str(&text).unwrap()
}

fn compact(source: &str) -> String {
    source
        .chars()
        .filter(|character| !character.is_whitespace())
        .collect()
}

#[test]
fn exposes_exactly_the_four_reviewed_commands() {
    let main = read("src/main.rs");
    let build = read("build.rs");
    let compact_main = compact(&main);
    let compact_build = compact(&build);

    assert_eq!(main.matches("#[tauri::command]").count(), 4);
    assert!(
        compact_main.contains(
            "tauri::generate_handler![client_info,module_list,module_health,module_invoke]"
        )
    );
    assert!(compact_build.contains(
        "constCOMMANDS:&[&str]=&[\"client_info\",\"module_list\",\"module_health\",\"module_invoke\""
    ));
    assert!(compact_build.contains(".commands(COMMANDS)"));
    for dangerous in [
        "std::process",
        "Command::new",
        "shell_plugin",
        "filesystem",
        "read_file",
        "write_file",
    ] {
        assert!(!main.contains(dangerous), "dangerous surface: {dangerous}");
        assert!(
            !build.contains(dangerous),
            "dangerous manifest: {dangerous}"
        );
    }
}

#[test]
fn creates_the_webview_before_isolated_module_supervisors() {
    let main = read("src/main.rs");
    let window = main.find("WebviewWindowBuilder::new").unwrap();
    let build = main[window..].find(".build()?").unwrap() + window;
    let supervisors = main
        .find("for module_id in supervisor_bridge.module_ids()")
        .unwrap();

    assert!(build < supervisors);
    assert!(main.contains("Arc<ClientBridge>"));
    assert!(!main.contains("Arc<Mutex<ClientBridge>>"));
    assert!(main.contains("bridge.supervise_module(&module_id)"));
}

#[test]
fn capability_contains_no_generic_native_permissions() {
    let capability = json("src-tauri/capabilities/main.json");
    let permissions = capability["permissions"]
        .as_array()
        .unwrap()
        .iter()
        .map(|value| value.as_str().unwrap())
        .collect::<BTreeSet<_>>();
    assert_eq!(
        permissions,
        BTreeSet::from([
            "allow-client-info",
            "allow-module-health",
            "allow-module-invoke",
            "allow-module-list",
        ])
    );
    assert_eq!(
        capability["remote"]["urls"],
        serde_json::json!(["https://cloud.belf.uz/*"])
    );
    let encoded = serde_json::to_string(&capability).unwrap();
    for denied in [
        "core:default",
        "shell:",
        "fs:",
        "process:",
        "http:",
        "opener:",
        "*:*",
    ] {
        assert!(!encoded.contains(denied), "dangerous permission: {denied}");
    }
}

#[test]
fn bootstrap_is_local_csp_restricted_and_has_no_node_build_step() {
    let config = json("src-tauri/tauri.conf.json");
    assert_eq!(config["build"]["frontendDist"], "../assets");
    assert_eq!(config["app"]["withGlobalTauri"], true);
    assert_eq!(
        config["app"]["security"]["capabilities"],
        serde_json::json!(["main"])
    );
    assert_eq!(config["app"]["windows"], serde_json::json!([]));

    let csp = config["app"]["security"]["csp"].as_str().unwrap();
    for required in [
        "default-src 'self'",
        "object-src 'none'",
        "frame-src 'none'",
    ] {
        assert!(csp.contains(required), "missing CSP directive: {required}");
    }
    assert!(!csp.contains("'unsafe-inline'"));
    assert!(!csp.contains("'unsafe-eval'"));

    let html = read("assets/index.html");
    assert!(html.contains("src=\"bootstrap.js\""));
    assert!(html.contains("href=\"styles.css\""));
    assert!(!html.contains("<iframe"));
    assert!(!html.contains("https://"));

    let script = read("assets/bootstrap.js");
    assert!(script.contains("window.__TAURI__.core.invoke"));
    assert!(script.contains("location.replace"));
    for denied in [
        "eval(",
        "new Function",
        "document.write",
        "innerHTML",
        "<iframe",
    ] {
        assert!(
            !script.contains(denied),
            "dangerous bootstrap API: {denied}"
        );
    }
    assert!(!app_root().join("package.json").exists());
}

#[test]
fn windows_installer_can_install_webview2_without_network_access() {
    let config = json("src-tauri/tauri.conf.json");
    assert_eq!(
        config["bundle"]["windows"]["webviewInstallMode"]["type"],
        "offlineInstaller"
    );
    assert_eq!(
        config["bundle"]["windows"]["webviewInstallMode"]["silent"],
        true
    );

    let icons = config["bundle"]["icon"].as_array().unwrap();
    for required in ["icons/icon.png", "icons/icon.ico", "icons/icon.icns"] {
        assert!(
            icons.iter().any(|icon| icon == required),
            "missing {required}"
        );
    }
}

#[test]
fn sdk_fixture_uses_the_versioned_install_layout() {
    let registry = json("tests/fixtures/registry.json");
    let module = &registry["modules"][0];
    let current = json("tests/fixtures/modules/employee-monitoring/current.json");
    let marker = json("tests/fixtures/modules/employee-monitoring/versions/0.1.0/module.json");
    let contract = json(
        "tests/fixtures/modules/employee-monitoring/versions/0.1.0/contracts/module.contract.json",
    );

    assert_eq!(module["id"], "employee-monitoring");
    assert_eq!(current["moduleId"], module["id"]);
    assert_eq!(marker["id"], module["id"]);
    assert_eq!(contract["moduleId"], module["id"]);
    assert_eq!(current["version"], module["version"]);
    assert_eq!(marker["version"], module["version"]);
    assert_eq!(contract["version"], module["version"]);
}
