use serde::Serialize;
use serde_json::{Value, json};
use thiserror::Error;

use crate::AuthorizationContext;
use crate::config::strict_https_origin;
use crate::{ConfigError, ModuleInvocation, ModuleManager, ModuleManagerError};

const MAX_ALLOWED_PAYLOAD_BYTES: usize = 1024 * 1024;

#[derive(Clone, Debug)]
pub enum BridgeRequest {
    ClientInfo,
    ModuleList,
    ModuleHealth {
        module_id: String,
    },
    ModuleInvoke {
        module_id: String,
        organization_id: String,
        command: String,
        idempotency_key: String,
        payload: Value,
    },
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
pub enum BridgeErrorCode {
    #[serde(rename = "BELF_CLIENT_UNKNOWN_MODULE")]
    UnknownModule,
    #[serde(rename = "BELF_CLIENT_MODULE_DISABLED")]
    ModuleDisabled,
    #[serde(rename = "BELF_CLIENT_COMMAND_NOT_DECLARED")]
    CommandNotDeclared,
    #[serde(rename = "BELF_CLIENT_PAYLOAD_TOO_LARGE")]
    PayloadTooLarge,
    #[serde(rename = "BELF_CLIENT_MODULE_FAILURE")]
    ModuleFailure,
    #[serde(rename = "BELF_CLIENT_INTERNAL_FAILURE")]
    InternalFailure,
    #[serde(rename = "BELF_CLIENT_AUTHORIZATION_REQUIRED")]
    AuthorizationRequired,
    #[serde(rename = "BELF_CLIENT_AUTHORIZATION_EXPIRED")]
    AuthorizationExpired,
    #[serde(rename = "BELF_CLIENT_ORGANIZATION_MISMATCH")]
    OrganizationMismatch,
    #[serde(rename = "BELF_CLIENT_PERMISSION_DENIED")]
    PermissionDenied,
}

#[derive(Clone, Debug, Eq, PartialEq, Serialize)]
pub struct BridgeError {
    pub code: BridgeErrorCode,
    pub message: &'static str,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct BridgeResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    data: Option<Value>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error: Option<BridgeError>,
}

impl BridgeResponse {
    pub fn is_ok(&self) -> bool {
        self.ok
    }

    pub fn data(&self) -> Option<&Value> {
        self.data.as_ref()
    }

    pub fn error(&self) -> Option<&BridgeError> {
        self.error.as_ref()
    }

    fn success(data: Value) -> Self {
        Self {
            ok: true,
            data: Some(data),
            error: None,
        }
    }

    fn failure(code: BridgeErrorCode, message: &'static str) -> Self {
        Self {
            ok: false,
            data: None,
            error: Some(BridgeError { code, message }),
        }
    }

    pub fn internal_failure() -> Self {
        Self::failure(
            BridgeErrorCode::InternalFailure,
            "The native client could not complete the request.",
        )
    }
}

pub struct ClientBridge {
    version: String,
    service_origin: String,
    modules: ModuleManager,
    payload_limit: usize,
    authorization: Option<AuthorizationContext>,
}

impl ClientBridge {
    pub fn new(
        version: impl Into<String>,
        service_origin: &str,
        modules: ModuleManager,
        payload_limit: usize,
        authorization: Option<AuthorizationContext>,
    ) -> Result<Self, BridgeConfigError> {
        let version = version.into();
        if version.is_empty() {
            return Err(BridgeConfigError::EmptyVersion);
        }
        let service_origin = strict_https_origin(service_origin)
            .map_err(BridgeConfigError::InvalidServiceOrigin)?
            .to_string();
        if payload_limit == 0 || payload_limit > MAX_ALLOWED_PAYLOAD_BYTES {
            return Err(BridgeConfigError::InvalidPayloadLimit(payload_limit));
        }
        Ok(Self {
            version,
            service_origin,
            modules,
            payload_limit,
            authorization,
        })
    }

    pub fn handle(&self, request: BridgeRequest) -> BridgeResponse {
        match request {
            BridgeRequest::ClientInfo => BridgeResponse::success(json!({
                "version": self.version,
                "protocolVersion": 1,
                "serviceOrigin": self.service_origin
            })),
            BridgeRequest::ModuleList => {
                BridgeResponse::success(json!({ "modules": self.modules.list() }))
            }
            BridgeRequest::ModuleHealth { module_id } => match self.modules.health(&module_id) {
                Ok(health) => BridgeResponse::success(json!({
                    "moduleId": module_id,
                    "health": health,
                    "events": self.take_authorized_events(&module_id)
                })),
                Err(error) => manager_error(error),
            },
            BridgeRequest::ModuleInvoke {
                module_id,
                organization_id,
                command,
                idempotency_key,
                payload,
            } => {
                let Some(authorization) = self.authorization.as_ref() else {
                    return BridgeResponse::failure(
                        BridgeErrorCode::AuthorizationRequired,
                        "Native module authorization is not available.",
                    );
                };
                if authorization.is_expired_at(chrono::Utc::now()) {
                    return BridgeResponse::failure(
                        BridgeErrorCode::AuthorizationExpired,
                        "Native module authorization has expired.",
                    );
                }
                if organization_id != authorization.organization_id() {
                    return BridgeResponse::failure(
                        BridgeErrorCode::OrganizationMismatch,
                        "The requested organization does not match this device authorization.",
                    );
                }
                if let Err(error) = self.modules.ensure_enabled(&module_id) {
                    return manager_error(error);
                }
                if !authorization.allows(&command) {
                    return BridgeResponse::failure(
                        BridgeErrorCode::PermissionDenied,
                        "The native module permission is not granted.",
                    );
                }
                let payload_bytes = serde_json::to_vec(&payload)
                    .map(|encoded| encoded.len())
                    .unwrap_or(usize::MAX);
                if payload_bytes > self.payload_limit {
                    return BridgeResponse::failure(
                        BridgeErrorCode::PayloadTooLarge,
                        "The native module request is too large.",
                    );
                }
                let invocation = ModuleInvocation {
                    module_id,
                    organization_id: authorization.organization_id().to_owned(),
                    device_id: authorization.device_id().to_owned(),
                    command,
                    idempotency_key,
                    payload,
                };
                match self.modules.invoke(&invocation) {
                    Ok(result) => BridgeResponse::success(result),
                    Err(error) => manager_error(error),
                }
            }
        }
    }

    pub fn module_ids(&self) -> Vec<String> {
        self.modules.module_ids()
    }

    fn take_authorized_events(
        &self,
        module_id: &str,
    ) -> Vec<belf_module_protocol::ProtocolEnvelope> {
        let Some(authorization) = self.authorization.as_ref() else {
            return Vec::new();
        };
        if authorization.is_expired_at(chrono::Utc::now()) {
            return Vec::new();
        }
        let mut events = self.modules.poll_events(module_id).unwrap_or_default();
        events.retain(|event| {
            event.organization_id.as_deref() == Some(authorization.organization_id())
                && event.device_id.as_deref() == Some(authorization.device_id())
        });
        events
    }

    pub fn supervise_module(&self, module_id: &str) {
        let _ = self.modules.supervise_module(module_id);
    }

    pub fn is_shutting_down(&self) -> bool {
        self.modules.is_shutting_down()
    }

    pub fn shutdown(&self) {
        self.modules.shutdown();
    }
}

fn manager_error(error: ModuleManagerError) -> BridgeResponse {
    match error {
        ModuleManagerError::UnknownModule(_) => BridgeResponse::failure(
            BridgeErrorCode::UnknownModule,
            "The requested native module is not installed.",
        ),
        ModuleManagerError::Disabled(_) => BridgeResponse::failure(
            BridgeErrorCode::ModuleDisabled,
            "The requested native module is disabled.",
        ),
        ModuleManagerError::Unavailable(_) => BridgeResponse::failure(
            BridgeErrorCode::ModuleFailure,
            "The requested native module is unavailable.",
        ),
        ModuleManagerError::CommandNotDeclared { .. } => BridgeResponse::failure(
            BridgeErrorCode::CommandNotDeclared,
            "The native module did not declare this command.",
        ),
        ModuleManagerError::Transport(_) => BridgeResponse::failure(
            BridgeErrorCode::ModuleFailure,
            "The native module request failed.",
        ),
        ModuleManagerError::DuplicateModule(_) => BridgeResponse::failure(
            BridgeErrorCode::ModuleFailure,
            "The native module inventory is invalid.",
        ),
    }
}

#[derive(Debug, Error)]
pub enum BridgeConfigError {
    #[error("client version must not be empty")]
    EmptyVersion,
    #[error("invalid client service origin")]
    InvalidServiceOrigin(#[source] ConfigError),
    #[error("invalid bridge payload limit {0}")]
    InvalidPayloadLimit(usize),
}
