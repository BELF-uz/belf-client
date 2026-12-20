use belf_client_core::NavigationPolicy;

#[test]
fn permits_only_the_configured_origin_and_bundled_assets() {
    let policy = NavigationPolicy::new("https://cloud.belf.uz/").unwrap();

    for allowed in [
        "https://cloud.belf.uz/",
        "https://cloud.belf.uz/workspace?tab=people#active",
        "tauri://localhost/index.html",
        "http://tauri.localhost/index.html",
        "https://tauri.localhost/index.html",
    ] {
        assert!(policy.allows(allowed), "expected {allowed:?} to be allowed");
    }
}

#[test]
fn rejects_foreign_schemes_origins_credentials_and_host_confusion() {
    let policy = NavigationPolicy::new("https://cloud.belf.uz/").unwrap();

    for denied in [
        "http://cloud.belf.uz/",
        "https://evil.example/",
        "https://cloud.belf.uz.evil.example/",
        "https://cloud.belf.uz@evil.example/",
        "https://user@cloud.belf.uz/",
        "https://cloud.belf.uz:444/",
        "blob:https://cloud.belf.uz/8f9bfbc4-9fed-4af2-bc65-3f53999fa7f8",
        "file:///etc/passwd",
        "data:text/html,hello",
        "javascript:alert(1)",
        "tauri://evil.example/index.html",
        "http://tauri.localhost.evil.example/index.html",
    ] {
        assert!(!policy.allows(denied), "expected {denied:?} to be denied");
    }
}
