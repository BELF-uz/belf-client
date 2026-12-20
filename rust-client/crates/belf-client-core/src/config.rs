use std::fs;
use std::path::{Component, Path, PathBuf};

use serde::Deserialize;
use thiserror::Error;
use url::Url;

use crate::{AuthorizationContext, AuthorizationContextError};

const MAX_CONFIG_BYTES: u64 = 64 * 1024;

#[derive(Clone, Debug)]
pub struct ClientConfig {
    service_origin: Url,
    registry_path: PathBuf,
    modules_root: PathBuf,
    authorization: Option<AuthorizationContext>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct RawClientConfig {
    service_origin: String,
    registry_path: PathBuf,
    modules_root: PathBuf,
    native_authorization: Option<RawAuthorizationContext>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct RawAuthorizationContext {
    organization_id: String,
    device_id: String,
    permissions: Vec<String>,
    expires_at: String,
}

impl ClientConfig {
    pub fn load(path: impl AsRef<Path>) -> Result<Self, ConfigError> {
        let path = path.as_ref();
        let metadata = fs::metadata(path).map_err(|source| ConfigError::Read {
            path: path.to_path_buf(),
            source,
        })?;
        if metadata.len() > MAX_CONFIG_BYTES {
            return Err(ConfigError::TooLarge(metadata.len()));
        }
        let bytes = fs::read(path).map_err(|source| ConfigError::Read {
            path: path.to_path_buf(),
            source,
        })?;
        let raw: RawClientConfig =
            serde_json::from_slice(&bytes).map_err(|source| ConfigError::InvalidJson {
                path: path.to_path_buf(),
                source,
            })?;
        let service_origin = strict_https_origin(&raw.service_origin)?;
        let authorization = raw
            .native_authorization
            .map(|authorization| {
                let expires_at = chrono::DateTime::parse_from_rfc3339(&authorization.expires_at)
                    .map_err(|_| ConfigError::InvalidAuthorizationExpiry)?
                    .with_timezone(&chrono::Utc);
                AuthorizationContext::new(
                    authorization.organization_id,
                    authorization.device_id,
                    authorization.permissions,
                    expires_at,
                )
                .map_err(ConfigError::InvalidAuthorization)
            })
            .transpose()?;
        let base = path.parent().unwrap_or_else(|| Path::new("."));
        Ok(Self {
            service_origin,
            registry_path: resolve_runtime_path(base, &raw.registry_path, "registryPath")?,
            modules_root: resolve_runtime_path(base, &raw.modules_root, "modulesRoot")?,
            authorization,
        })
    }

    pub fn service_origin(&self) -> &str {
        self.service_origin.as_str()
    }

    pub fn service_url(&self) -> &Url {
        &self.service_origin
    }

    pub fn registry_path(&self) -> &Path {
        &self.registry_path
    }

    pub fn modules_root(&self) -> &Path {
        &self.modules_root
    }

    pub fn authorization(&self) -> Option<&AuthorizationContext> {
        self.authorization.as_ref()
    }
}

pub(crate) fn strict_https_origin(value: &str) -> Result<Url, ConfigError> {
    let mut url = Url::parse(value).map_err(|_| ConfigError::UnsafeServiceOrigin {
        value: value.to_owned(),
    })?;
    let host = url.host_str().unwrap_or_default();
    let is_origin = url.scheme() == "https"
        && !url.cannot_be_a_base()
        && !host.is_empty()
        && !host.contains('*')
        && url.username().is_empty()
        && url.password().is_none()
        && matches!(url.path(), "" | "/")
        && url.query().is_none()
        && url.fragment().is_none();
    if !is_origin {
        return Err(ConfigError::UnsafeServiceOrigin {
            value: value.to_owned(),
        });
    }
    url.set_path("/");
    Ok(url)
}

fn resolve_runtime_path(
    base: &Path,
    configured: &Path,
    field: &'static str,
) -> Result<PathBuf, ConfigError> {
    if configured.as_os_str().is_empty() {
        return Err(ConfigError::UnsafePath {
            field,
            path: configured.to_path_buf(),
        });
    }
    if configured.is_absolute() {
        return Ok(configured.to_path_buf());
    }
    if !configured
        .components()
        .all(|component| matches!(component, Component::Normal(_)))
    {
        return Err(ConfigError::UnsafePath {
            field,
            path: configured.to_path_buf(),
        });
    }
    Ok(base.join(configured))
}

#[derive(Debug, Error)]
pub enum ConfigError {
    #[error("failed to read client configuration `{path}`: {source}")]
    Read {
        path: PathBuf,
        #[source]
        source: std::io::Error,
    },
    #[error("client configuration is too large ({0} bytes)")]
    TooLarge(u64),
    #[error("client configuration `{path}` is invalid: {source}")]
    InvalidJson {
        path: PathBuf,
        #[source]
        source: serde_json::Error,
    },
    #[error("unsafe BELF service origin `{value}`")]
    UnsafeServiceOrigin { value: String },
    #[error("unsafe client configuration path in `{field}`: `{path}`")]
    UnsafePath { field: &'static str, path: PathBuf },
    #[error("native authorization expiry must be an RFC 3339 timestamp")]
    InvalidAuthorizationExpiry,
    #[error("native authorization context is invalid: {0}")]
    InvalidAuthorization(#[source] AuthorizationContextError),
}
