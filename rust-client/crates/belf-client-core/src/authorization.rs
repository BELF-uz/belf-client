use std::collections::BTreeSet;

use belf_module_protocol::is_canonical_module_id;
use chrono::{DateTime, Utc};
use thiserror::Error;

#[derive(Clone, Debug)]
pub struct AuthorizationContext {
    organization_id: String,
    device_id: String,
    permissions: BTreeSet<String>,
    expires_at: DateTime<Utc>,
}

impl AuthorizationContext {
    pub fn new<I, S>(
        organization_id: impl Into<String>,
        device_id: impl Into<String>,
        permissions: I,
        expires_at: DateTime<Utc>,
    ) -> Result<Self, AuthorizationContextError>
    where
        I: IntoIterator<Item = S>,
        S: AsRef<str>,
    {
        let organization_id = organization_id.into();
        let device_id = device_id.into();
        if !is_opaque_id(&organization_id) {
            return Err(AuthorizationContextError::InvalidOrganization);
        }
        if !is_opaque_id(&device_id) {
            return Err(AuthorizationContextError::InvalidDevice);
        }
        let mut declared = BTreeSet::new();
        for permission in permissions {
            let permission = permission.as_ref();
            if !is_permission_id(permission) {
                return Err(AuthorizationContextError::InvalidPermission);
            }
            if !declared.insert(permission.to_owned()) {
                return Err(AuthorizationContextError::DuplicatePermission);
            }
        }
        if declared.is_empty() {
            return Err(AuthorizationContextError::EmptyPermissions);
        }
        Ok(Self {
            organization_id,
            device_id,
            permissions: declared,
            expires_at,
        })
    }

    pub fn organization_id(&self) -> &str {
        &self.organization_id
    }

    pub fn device_id(&self) -> &str {
        &self.device_id
    }

    pub fn expires_at(&self) -> DateTime<Utc> {
        self.expires_at
    }

    pub fn is_expired_at(&self, now: DateTime<Utc>) -> bool {
        now >= self.expires_at
    }

    pub fn allows(&self, permission: &str) -> bool {
        self.permissions.contains(permission)
    }
}

fn is_opaque_id(value: &str) -> bool {
    (1..=160).contains(&value.len())
        && value
            .as_bytes()
            .first()
            .is_some_and(u8::is_ascii_alphanumeric)
        && value
            .bytes()
            .all(|byte| byte.is_ascii_alphanumeric() || matches!(byte, b'_' | b'-' | b'.' | b':'))
}

fn is_permission_id(value: &str) -> bool {
    let Some((owner, local)) = value.split_once('.') else {
        return false;
    };
    !local.contains('.')
        && is_canonical_module_id(owner)
        && is_canonical_module_id(local)
        && value.len() <= 192
}

#[derive(Clone, Copy, Debug, Eq, Error, PartialEq)]
pub enum AuthorizationContextError {
    #[error("authorization organization ID is invalid")]
    InvalidOrganization,
    #[error("authorization device ID is invalid")]
    InvalidDevice,
    #[error("authorization permissions must not be empty")]
    EmptyPermissions,
    #[error("authorization permission is invalid")]
    InvalidPermission,
    #[error("authorization permission is duplicated")]
    DuplicatePermission,
}
