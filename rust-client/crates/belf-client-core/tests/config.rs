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
        let root = std::env::temp_dir().join(format!(
            "belf-client-config-{}-{}",
            std::process::id(),
            NEXT_DIR.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir_all(&root).unwrap();
        let path = root.join("client.json");
        fs::write(
            &path,
            serde_json::to_vec_pretty(&json!({
                "serviceOrigin": origin,
                "registryPath": "runtime/registry.json",
                "modulesRoot": "runtime/modules"
            }))
            .unwrap(),
        )
        .unwrap();
        Self { root, path }
    }

    fn path(&self) -> &Path {
        &self.path
    }
}

impl Drop for TempConfig {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.root);
    }
}

#[test]
fn loads_and_normalizes_a_strict_https_origin() {
    let fixture = TempConfig::write("https://app.belf.uz:443");

    let config = ClientConfig::load(fixture.path()).unwrap();

    assert_eq!(config.service_origin(), "https://app.belf.uz/");
    assert_eq!(
        config.registry_path(),
        fixture.root.join("runtime/registry.json")
    );
    assert_eq!(config.modules_root(), fixture.root.join("runtime/modules"));
}

#[test]
fn rejects_origins_that_are_not_exact_safe_origins() {
    for origin in [
        "http://app.belf.uz",
        "https://user:secret@app.belf.uz",
        "https://app.belf.uz/path",
        "https://app.belf.uz?debug=true",
        "https://app.belf.uz/#fragment",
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
