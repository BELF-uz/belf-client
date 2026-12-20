use std::fs;
use std::path::{Path, PathBuf};

fn app_root() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .expect("src-tauri has an application parent")
        .to_path_buf()
}

fn rust_root() -> PathBuf {
    app_root().ancestors().nth(2).unwrap().to_path_buf()
}

fn repository_root() -> PathBuf {
    app_root().ancestors().nth(3).unwrap().to_path_buf()
}

fn read(root: &Path, relative: &str) -> String {
    let path = root.join(relative);
    fs::read_to_string(&path).unwrap_or_else(|error| panic!("{}: {error}", path.display()))
}

#[test]
fn release_documentation_is_complete_and_distinguishes_build_from_runtime() {
    for relative in [
        "README.md",
        "docs/architecture.md",
        "docs/configuration.md",
        "docs/module-integration.md",
        "docs/packaging.md",
    ] {
        let document = read(&rust_root(), relative);
        assert!(document.starts_with("# "), "{relative} needs a title");
        assert!(document.contains("## "), "{relative} needs sections");
        for placeholder in ["TODO", "TBD", "FIXME"] {
            assert!(!document.contains(placeholder), "{relative}: {placeholder}");
        }
    }

    let readme = read(&rust_root(), "README.md");
    assert!(readme.contains("Rust and Cargo are build-time dependencies"));
    assert!(readme.contains("do not need Rust, Cargo, Node.js, or the .NET SDK"));
    assert!(readme.contains("existing C# client remains unchanged"));

    let architecture = read(&rust_root(), "docs/architecture.md");
    assert!(architecture.contains("Module Protocol v1"));
    assert!(architecture.contains("no hard-coded module IDs"));
    assert!(architecture.contains("organization -> module -> permission"));

    let configuration = read(&rust_root(), "docs/configuration.md");
    assert!(configuration.contains("BELF_CLIENT_CONFIG"));
    assert!(configuration.contains("serviceOrigin"));
    assert!(configuration.contains("registryPath"));
    assert!(configuration.contains("modulesRoot"));

    let packaging = read(&rust_root(), "docs/packaging.md");
    for required in ["NSIS", "MSI", "DMG", "AppImage", "deb", "offlineInstaller"] {
        assert!(packaging.contains(required), "packaging missing {required}");
    }
}

#[test]
fn ci_builds_and_checks_each_supported_desktop_family() {
    let workflow = read(&repository_root(), ".github/workflows/rust-client.yml");
    for required in [
        "ubuntu-24.04",
        "windows-latest",
        "macos-latest",
        "actions/checkout@v4",
        "actions/upload-artifact@v4",
        "cargo test --workspace",
        "cargo clippy --workspace --all-targets -- -D warnings",
        "--features desktop-runtime",
        "scripts/verify-runtime-package.sh",
        "belf-sdk",
    ] {
        assert!(workflow.contains(required), "workflow missing {required}");
    }
    assert!(!workflow.contains("continue-on-error: true"));
}

#[test]
fn package_verifier_rejects_developer_toolchains_in_runtime_payloads() {
    let verifier = read(&rust_root(), "scripts/verify-runtime-package.sh");
    let lowercase = verifier.to_ascii_lowercase();
    for forbidden in [
        "rustc", "cargo", "rustup", "node", "npm", "dotnet", "msbuild",
    ] {
        assert!(
            lowercase.contains(forbidden),
            "verifier missing {forbidden}"
        );
    }
    for required in ["belf-desktop", "find", "case", "exit 1"] {
        assert!(verifier.contains(required), "verifier missing {required}");
    }
}
