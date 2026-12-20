use serde::Serialize;
use serde_json::{Value, json};
use thiserror::Error;

use crate::{ModuleInvocation, ModuleManager, ModuleManagerError};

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
}

pub struct ClientBridge {
    version: String,
    modules: ModuleManager,
    payload_limit: usize,
}

impl ClientBridge {
    pub fn new(
        version: impl Into<String>,
        modules: ModuleManager,
        payload_limit: usize,
    ) -> Result<Self, BridgeConfigError> {
        let version = version.into();
        if version.is_empty() {
            return Err(BridgeConfigError::EmptyVersion);
        }
        if payload_limit == 0 || payload_limit > MAX_ALLOWED_PAYLOAD_BYTES {
            return Err(BridgeConfigError::InvalidPayloadLimit(payload_limit));
        }
        Ok(Self {
            version,
            modules,
            payload_limit,
        })
    }

    pub fn handle(&mut self, request: BridgeRequest) -> BridgeResponse {
        match request {
            BridgeRequest::ClientInfo => BridgeResponse::success(json!({
                "version": self.version,
                "protocolVersion": 1
            })),
            BridgeRequest::ModuleList => {
                BridgeResponse::success(json!({ "modules": self.modules.list() }))
            }
            BridgeRequest::ModuleHealth { module_id } => match self.modules.health(&module_id) {
                Ok(health) => BridgeResponse::success(json!({
                    "moduleId": module_id,
                    "health": health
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
                    organization_id,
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

    pub fn shutdown(&mut self) {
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
    #[error("invalid bridge payload limit {0}")]
    InvalidPayloadLimit(usize),
}
