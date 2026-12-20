use std::fs;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

use belf_client_core::{ClientConfig, ConfigError};
use serde_json::json;

static NEXT_DIR: AtomicU64 = AtomicU64::new(0);

struct TempConfig {
    root: PathBuf,
    path: PathBuf,
}

impl TempConfig {
    fn write(origin: &str) -> Self {
        Self::write_value(json!({
            "serviceOrigin": origin,
            "registryPath": "runtime/registry.json",
            "modulesRoot": "runtime/modules"
        }))
    }

    fn write_value(value: serde_json::Value) -> Self {
        let root = std::env::temp_dir().join(format!(
            "belf-client-config-{}-{}",
            std::process::id(),
            NEXT_DIR.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir_all(&root).unwrap();
        let path = root.join("client.json");
        fs::write(&path, serde_json::to_vec_pretty(&value).unwrap()).unwrap();
        Self { root, path }
    }

    fn path(&self) -> &Path {
        &self.path
    }
}

#[test]
fn loads_host_owned_native_authorization_context() {
    let fixture = TempConfig::write_value(json!({
        "serviceOrigin": "https://cloud.belf.uz/",
        "registryPath": "runtime/registry.json",
        "modulesRoot": "runtime/modules",
        "nativeAuthorization": {
            "organizationId": "org_123",
            "deviceId": "device_123",
            "permissions": ["employee-monitoring.status"],
            "expiresAt": "2099-01-01T00:00:00Z"
        }
    }));

    let config = ClientConfig::load(fixture.path()).unwrap();
    let authorization = config.authorization().unwrap();

    assert_eq!(authorization.organization_id(), "org_123");
    assert_eq!(authorization.device_id(), "device_123");
    assert!(authorization.allows("employee-monitoring.status"));
}

impl Drop for TempConfig {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.root);
    }
}

#[test]
fn loads_and_normalizes_a_strict_https_origin() {
    let fixture = TempConfig::write("https://cloud.belf.uz:443");

    let config = ClientConfig::load(fixture.path()).unwrap();

    assert_eq!(config.service_origin(), "https://cloud.belf.uz/");
    assert_eq!(
        config.registry_path(),
        fixture.root.join("runtime/registry.json")
    );
    assert_eq!(config.modules_root(), fixture.root.join("runtime/modules"));
}

#[test]
fn rejects_origins_that_are_not_exact_safe_origins() {
    for origin in [
        "http://cloud.belf.uz",
        "https://user:secret@cloud.belf.uz",
        "https://cloud.belf.uz/path",
        "https://cloud.belf.uz?debug=true",
        "https://cloud.belf.uz/#fragment",
        "https://*.belf.uz",
    ] {
        let fixture = TempConfig::write(origin);
        let error = ClientConfig::load(fixture.path()).unwrap_err();
        assert!(
            matches!(error, ConfigError::UnsafeServiceOrigin { .. }),
            "origin {origin:?} returned {error:?}"
        );
    }
}
