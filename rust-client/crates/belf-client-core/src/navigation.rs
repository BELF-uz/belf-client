use url::{Origin, Url};

use crate::{ConfigError, config::strict_https_origin};

#[derive(Clone, Debug)]
pub struct NavigationPolicy {
    service_origin: Origin,
}

impl NavigationPolicy {
    pub fn new(service_origin: &str) -> Result<Self, ConfigError> {
        Ok(Self {
            service_origin: strict_https_origin(service_origin)?.origin(),
        })
    }

    pub fn allows(&self, candidate: &str) -> bool {
        let Ok(url) = Url::parse(candidate) else {
            return false;
        };
        if !url.username().is_empty() || url.password().is_some() {
            return false;
        }
        if url.scheme() == "https" && url.origin() == self.service_origin {
            return true;
        }
        is_bundled_asset_origin(&url)
    }
}

fn is_bundled_asset_origin(url: &Url) -> bool {
    if url.port().is_some() {
        return false;
    }
    matches!(
        (url.scheme(), url.host_str()),
        ("tauri", Some("localhost")) | ("http" | "https", Some("tauri.localhost"))
    )
}
