use belf_client_core::NavigationPolicy;

#[test]
fn permits_only_the_configured_origin_and_bundled_assets() {
    let policy = NavigationPolicy::new("https://app.belf.uz/").unwrap();

    for allowed in [
        "https://app.belf.uz/",
        "https://app.belf.uz/workspace?tab=people#active",
        "tauri://localhost/index.html",
        "http://tauri.localhost/index.html",
        "https://tauri.localhost/index.html",
    ] {
        assert!(policy.allows(allowed), "expected {allowed:?} to be allowed");
    }
}

#[test]
fn rejects_foreign_schemes_origins_credentials_and_host_confusion() {
    let policy = NavigationPolicy::new("https://app.belf.uz/").unwrap();

    for denied in [
        "http://app.belf.uz/",
        "https://evil.example/",
        "https://app.belf.uz.evil.example/",
        "https://app.belf.uz@evil.example/",
        "https://user@app.belf.uz/",
        "https://app.belf.uz:444/",
        "file:///etc/passwd",
        "data:text/html,hello",
        "javascript:alert(1)",
        "tauri://evil.example/index.html",
        "http://tauri.localhost.evil.example/index.html",
    ] {
        assert!(!policy.allows(denied), "expected {denied:?} to be denied");
    }
}
