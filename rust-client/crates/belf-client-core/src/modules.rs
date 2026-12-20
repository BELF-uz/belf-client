use std::collections::{BTreeMap, BTreeSet};

use belf_module_protocol::is_canonical_module_id;
use serde::Serialize;
use serde_json::Value;
use thiserror::Error;

#[derive(Clone, Debug)]
pub struct ModuleDefinition {
    id: String,
    version: String,
    enabled: bool,
    commands: BTreeSet<String>,
}

impl ModuleDefinition {
    pub fn new<I, S>(
        id: impl Into<String>,
        version: impl Into<String>,
        enabled: bool,
        commands: I,
    ) -> Result<Self, ModuleDefinitionError>
    where
        I: IntoIterator<Item = S>,
        S: AsRef<str>,
    {
        let id = id.into();
        let version = version.into();
        if !is_canonical_module_id(&id) {
            return Err(ModuleDefinitionError::InvalidId(id));
        }
        if version.is_empty() || version.len() > 128 {
            return Err(ModuleDefinitionError::InvalidVersion(version));
        }
        let mut declared = BTreeSet::new();
        for command in commands {
            let command = command.as_ref();
            if !is_declared_name(&id, command) {
                return Err(ModuleDefinitionError::InvalidCommand(command.to_owned()));
            }
            if !declared.insert(command.to_owned()) {
                return Err(ModuleDefinitionError::DuplicateCommand(command.to_owned()));
            }
        }
        Ok(Self {
            id,
            version,
            enabled,
            commands: declared,
        })
    }

    pub fn id(&self) -> &str {
        &self.id
    }

    pub fn version(&self) -> &str {
        &self.version
    }

    pub fn enabled(&self) -> bool {
        self.enabled
    }

    pub fn commands(&self) -> &BTreeSet<String> {
        &self.commands
    }
}

fn is_declared_name(module_id: &str, value: &str) -> bool {
    let Some(suffix) = value.strip_prefix(&format!("{module_id}.")) else {
        return false;
    };
    !suffix.is_empty()
        && value.len() <= 192
        && suffix.split('.').all(|segment| {
            !segment.is_empty()
                && segment.bytes().all(|byte| {
                    byte.is_ascii_lowercase()
                        || byte.is_ascii_digit()
                        || matches!(byte, b'-' | b'_')
                })
        })
}

#[derive(Clone, Debug, PartialEq)]
pub struct ModuleInvocation {
    pub module_id: String,
    pub organization_id: String,
    pub command: String,
    pub idempotency_key: String,
    pub payload: Value,
}

pub trait ModuleTransport: Send {
    fn invoke(&mut self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError>;

    fn health(&self, _module_id: &str) -> ModuleRuntimeHealth {
        ModuleRuntimeHealth::Unavailable
    }

    fn shutdown(&mut self) {}
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "kebab-case")]
pub enum ModuleRuntimeHealth {
    Ready,
    Unhealthy,
    Exited,
    Unavailable,
}

#[derive(Debug, Error)]
#[error("native module transport failed")]
pub struct ModuleTransportError {
    diagnostic: String,
}

impl ModuleTransportError {
    pub fn new(diagnostic: impl Into<String>) -> Self {
        Self {
            diagnostic: diagnostic.into(),
        }
    }

    pub fn diagnostic(&self) -> &str {
        &self.diagnostic
    }
}

#[derive(Clone, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ModuleSummary {
    pub id: String,
    pub version: String,
    pub enabled: bool,
}

pub struct ModuleManager {
    modules: BTreeMap<String, ModuleDefinition>,
    transport: Box<dyn ModuleTransport>,
}

impl ModuleManager {
    pub fn new(
        definitions: impl IntoIterator<Item = ModuleDefinition>,
        transport: Box<dyn ModuleTransport>,
    ) -> Result<Self, ModuleManagerError> {
        let mut modules = BTreeMap::new();
        for definition in definitions {
            let id = definition.id.clone();
            if modules.insert(id.clone(), definition).is_some() {
                return Err(ModuleManagerError::DuplicateModule(id));
            }
        }
        Ok(Self { modules, transport })
    }

    pub fn list(&self) -> Vec<ModuleSummary> {
        self.modules
            .values()
            .map(|module| ModuleSummary {
                id: module.id.clone(),
                version: module.version.clone(),
                enabled: module.enabled,
            })
            .collect()
    }

    pub fn health(&self, module_id: &str) -> Result<ModuleRuntimeHealth, ModuleManagerError> {
        let module = self.module(module_id)?;
        if !module.enabled {
            return Ok(ModuleRuntimeHealth::Unavailable);
        }
        Ok(self.transport.health(module_id))
    }

    pub fn invoke(&mut self, invocation: &ModuleInvocation) -> Result<Value, ModuleManagerError> {
        let module = self.module(&invocation.module_id)?;
        if !module.enabled {
            return Err(ModuleManagerError::Disabled(invocation.module_id.clone()));
        }
        if !module.commands.contains(&invocation.command) {
            return Err(ModuleManagerError::CommandNotDeclared {
                module_id: invocation.module_id.clone(),
                command: invocation.command.clone(),
            });
        }
        self.transport
            .invoke(invocation)
            .map_err(ModuleManagerError::Transport)
    }

    pub fn shutdown(&mut self) {
        self.transport.shutdown();
    }

    fn module(&self, module_id: &str) -> Result<&ModuleDefinition, ModuleManagerError> {
        self.modules
            .get(module_id)
            .ok_or_else(|| ModuleManagerError::UnknownModule(module_id.to_owned()))
    }
}

#[derive(Debug, Error)]
pub enum ModuleDefinitionError {
    #[error("invalid module ID `{0}`")]
    InvalidId(String),
    #[error("invalid module version `{0}`")]
    InvalidVersion(String),
    #[error("invalid module command `{0}`")]
    InvalidCommand(String),
    #[error("duplicate module command `{0}`")]
    DuplicateCommand(String),
}

#[derive(Debug, Error)]
pub enum ModuleManagerError {
    #[error("duplicate module `{0}`")]
    DuplicateModule(String),
    #[error("unknown module `{0}`")]
    UnknownModule(String),
    #[error("module `{0}` is disabled")]
    Disabled(String),
    #[error("command `{command}` is not declared by module `{module_id}`")]
    CommandNotDeclared { module_id: String, command: String },
    #[error(transparent)]
    Transport(#[from] ModuleTransportError),
}
