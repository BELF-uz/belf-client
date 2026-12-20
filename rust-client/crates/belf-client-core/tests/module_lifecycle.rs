use std::collections::BTreeSet;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Duration;

use belf_client_core::{ModuleInvocation, ModuleManager, ModuleManagerError, ModuleRuntimeHealth};
use belf_module_host::HostLimits;
use serde_json::{Value, json};

static NEXT_ROOT: AtomicU64 = AtomicU64::new(0);

struct RuntimeFixture {
    root: PathBuf,
    registry: PathBuf,
    modules_root: PathBuf,
    descriptors: Vec<Value>,
}

impl RuntimeFixture {
    fn new(name: &str) -> Self {
        let root = std::env::temp_dir().join(format!(
            "belf-client-lifecycle-{name}-{}-{}",
            std::process::id(),
            NEXT_ROOT.fetch_add(1, Ordering::Relaxed)
        ));
        let modules_root = root.join("modules");
        fs::create_dir_all(&modules_root).unwrap();
        Self {
            registry: root.join("registry.json"),
            root,
            modules_root,
            descriptors: Vec::new(),
        }
    }

    fn add_installed(&mut self, module_id: &str, mode: &str, disabled: bool) {
        let version_root = self.modules_root.join(module_id).join("versions/0.1.0");
        fs::create_dir_all(version_root.join("bin")).unwrap();
        fs::create_dir_all(version_root.join("contracts")).unwrap();
        fs::write(
            self.modules_root.join(module_id).join("current.json"),
            serde_json::to_vec(&json!({
                "moduleId": module_id,
                "version": "0.1.0"
            }))
            .unwrap(),
        )
        .unwrap();
        fs::write(
            version_root.join("module.json"),
            serde_json::to_vec(&json!({ "id": module_id, "version": "0.1.0" })).unwrap(),
        )
        .unwrap();
        fs::write(version_root.join("fixture-mode"), mode).unwrap();
        fs::write(version_root.join("fixture-module-id"), module_id).unwrap();
        fs::write(
            version_root.join("contracts/module.contract.json"),
            serde_json::to_vec_pretty(&contract(module_id)).unwrap(),
        )
        .unwrap();

        let executable = version_root.join("bin").join(fixture_executable_name());
        fs::copy(
            env!("CARGO_BIN_EXE_belf-client-module-fixture"),
            &executable,
        )
        .unwrap();
        make_executable(&executable);
        if disabled {
            fs::write(
                self.modules_root.join(module_id).join("disabled.json"),
                b"{}\n",
            )
            .unwrap();
        }
        self.descriptors.push(descriptor(module_id));
    }

    fn add_missing(&mut self, module_id: &str) {
        self.descriptors.push(descriptor(module_id));
    }

    fn finish(mut self) -> Self {
        self.descriptors.sort_by(|left, right| {
            left["id"]
                .as_str()
                .unwrap()
                .cmp(right["id"].as_str().unwrap())
        });
        fs::write(
            &self.registry,
            serde_json::to_vec_pretty(&json!({
                "schemaVersion": 1,
                "generatorVersion": "0.1.0",
                "modules": self.descriptors
            }))
            .unwrap(),
        )
        .unwrap();
        self
    }

    fn start(&self) -> ModuleManager {
        ModuleManager::start_enabled(
            &self.registry,
            &self.modules_root,
            "0.1.0",
            "0.1.0",
            &BTreeSet::from(["native-module-stdio-v1".to_owned()]),
            limits(),
        )
        .unwrap()
    }
}

impl Drop for RuntimeFixture {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.root);
    }
}

fn descriptor(module_id: &str) -> Value {
    json!({
        "id": module_id,
        "version": "0.1.0",
        "directory": module_id,
        "manifest": format!("{module_id}/belf.module.yaml"),
        "contract": format!("{module_id}/contracts/module.contract.json"),
        "compatibility": { "core": ">=0.1.0, <1.0.0", "protocol": 1 },
        "runtime": {
            "kind": "native",
            "language": "rust",
            "entrypoint": format!("bin/{}", fixture_executable_name())
        },
        "clientRequirements": {
            "required": true,
            "version": ">=0.1.0, <1.0.0",
            "capabilities": ["native-module-stdio-v1"]
        }
    })
}

fn contract(module_id: &str) -> Value {
    json!({
        "schemaVersion": 1,
        "moduleId": module_id,
        "version": "0.1.0",
        "types": {},
        "commands": [{
            "id": format!("{module_id}.status"),
            "input": "StatusInput",
            "output": "StatusResult"
        }],
        "events": []
    })
}

fn invocation(module_id: &str) -> ModuleInvocation {
    ModuleInvocation {
        module_id: module_id.to_owned(),
        organization_id: "org_123".to_owned(),
        command: format!("{module_id}.status"),
        idempotency_key: format!("idem_{module_id}"),
        payload: json!({}),
    }
}

fn limits() -> HostLimits {
    HostLimits {
        startup_timeout: Duration::from_millis(300),
        command_timeout: Duration::from_millis(80),
        shutdown_timeout: Duration::from_millis(100),
        ..HostLimits::default()
    }
}

fn fixture_executable_name() -> &'static str {
    if cfg!(windows) {
        "belf-client-module-fixture.exe"
    } else {
        "belf-client-module-fixture"
    }
}

#[cfg(unix)]
fn make_executable(path: &Path) {
    use std::os::unix::fs::PermissionsExt;
    let mut permissions = fs::metadata(path).unwrap().permissions();
    permissions.set_mode(0o755);
    fs::set_permissions(path, permissions).unwrap();
}

#[cfg(not(unix))]
fn make_executable(_path: &Path) {}

#[test]
fn starts_a_compatible_module_invokes_it_and_shuts_it_down() {
    let mut fixture = RuntimeFixture::new("compatible");
    fixture.add_installed("employee-monitoring", "normal", false);
    let fixture = fixture.finish();
    let mut manager = fixture.start();

    assert_eq!(
        manager.health("employee-monitoring").unwrap(),
        ModuleRuntimeHealth::Ready
    );
    assert_eq!(
        manager.invoke(&invocation("employee-monitoring")).unwrap(),
        json!({ "accepted": true })
    );

    manager.shutdown();
    assert_eq!(
        manager.health("employee-monitoring").unwrap(),
        ModuleRuntimeHealth::Exited
    );
}

#[test]
fn missing_and_disabled_modules_do_not_hide_each_other() {
    let mut fixture = RuntimeFixture::new("isolated");
    fixture.add_missing("calendar");
    fixture.add_installed("employee-monitoring", "normal", true);
    let fixture = fixture.finish();
    let mut manager = fixture.start();

    assert_eq!(manager.list().len(), 2);
    assert_eq!(
        manager.health("calendar").unwrap(),
        ModuleRuntimeHealth::Unavailable
    );
    assert!(matches!(
        manager.invoke(&invocation("calendar")),
        Err(ModuleManagerError::Unavailable(_))
    ));
    assert!(matches!(
        manager.invoke(&invocation("employee-monitoring")),
        Err(ModuleManagerError::Disabled(_))
    ));
}

#[test]
fn timeout_and_crash_are_isolated_runtime_states() {
    let mut fixture = RuntimeFixture::new("failure-states");
    fixture.add_installed("crash-reporter", "crash", false);
    fixture.add_installed("employee-monitoring", "timeout", false);
    let fixture = fixture.finish();
    let mut manager = fixture.start();

    assert!(manager.invoke(&invocation("crash-reporter")).is_err());
    assert!(matches!(
        manager.health("crash-reporter").unwrap(),
        ModuleRuntimeHealth::Exited | ModuleRuntimeHealth::Unhealthy
    ));

    assert!(manager.invoke(&invocation("employee-monitoring")).is_err());
    assert_eq!(
        manager.health("employee-monitoring").unwrap(),
        ModuleRuntimeHealth::Unhealthy
    );
}

#[test]
fn polls_id_only_events_without_confusing_them_with_results() {
    let mut fixture = RuntimeFixture::new("events");
    fixture.add_installed("employee-monitoring", "event", false);
    let fixture = fixture.finish();
    let mut manager = fixture.start();

    manager.invoke(&invocation("employee-monitoring")).unwrap();
    let events = manager.poll_events("employee-monitoring").unwrap();

    assert_eq!(events.len(), 1);
    assert_eq!(
        events[0].payload,
        json!({ "observationId": "observation_123" })
    );
}
