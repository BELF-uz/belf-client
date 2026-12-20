use std::collections::{BTreeMap, BTreeSet};
use std::fs;
use std::path::{Component, Path};

use belf_module_host::{
    HealthState, HostLimits, InstallError, InstalledModule, ModuleProcess, RegistryError,
    RuntimeModule, RuntimeRegistry,
};
use belf_module_protocol::{MessageKind, ProtocolEnvelope, is_canonical_module_id};
use chrono::{SecondsFormat, Utc};
use semver::{Version, VersionReq};
use serde::{Deserialize, Serialize};
use serde_json::Value;
use thiserror::Error;

const MAX_CONTRACT_BYTES: u64 = 1024 * 1024;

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
        if Version::parse(&version).is_err() {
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
        ModuleRuntimeHealth::Ready
    }

    fn poll_events(
        &mut self,
        _module_id: &str,
    ) -> Result<Vec<ProtocolEnvelope>, ModuleTransportError> {
        Ok(Vec::new())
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

    pub fn start_enabled(
        registry_path: &Path,
        modules_root: &Path,
        core_version: &str,
        client_version: &str,
        client_capabilities: &BTreeSet<String>,
        limits: HostLimits,
    ) -> Result<Self, RuntimeInventoryError> {
        let core_version = Version::parse(core_version).map_err(|source| {
            RuntimeInventoryError::InvalidCoreVersion {
                version: core_version.to_owned(),
                source,
            }
        })?;
        let client_version = Version::parse(client_version).map_err(|source| {
            RuntimeInventoryError::InvalidClientVersion {
                version: client_version.to_owned(),
                source,
            }
        })?;
        let registry = RuntimeRegistry::load(registry_path, &core_version)?;
        let mut definitions = Vec::new();
        let mut transport = HostModuleTransport::default();

        for unavailable in registry.unavailable {
            transport.failures.insert(
                unavailable.id.clone(),
                format!("registry compatibility: {:?}", unavailable.reason),
            );
            definitions.push(ModuleDefinition::new(
                unavailable.id,
                unavailable.version,
                true,
                std::iter::empty::<&str>(),
            )?);
        }

        for module in registry.modules {
            let mut enabled = true;
            let mut commands = Vec::new();
            let mut installed = None;

            if let Err(reason) =
                check_client_requirements(&module, &client_version, client_capabilities)
            {
                transport.failures.insert(module.id.clone(), reason);
            } else {
                match InstalledModule::resolve(modules_root, &module) {
                    Ok(resolved) => match load_runtime_contract(&resolved, &module) {
                        Ok(declared) => {
                            commands = declared;
                            installed = Some(resolved);
                        }
                        Err(reason) => {
                            transport.failures.insert(module.id.clone(), reason);
                        }
                    },
                    Err(InstallError::Disabled(_)) => {
                        enabled = false;
                    }
                    Err(error) => {
                        transport
                            .failures
                            .insert(module.id.clone(), error.to_string());
                    }
                }
            }

            let definition = match ModuleDefinition::new(
                module.id.clone(),
                module.version.clone(),
                enabled,
                &commands,
            ) {
                Ok(definition) => definition,
                Err(error) => {
                    commands.clear();
                    installed = None;
                    transport
                        .failures
                        .insert(module.id.clone(), error.to_string());
                    ModuleDefinition::new(
                        module.id.clone(),
                        module.version.clone(),
                        enabled,
                        std::iter::empty::<&str>(),
                    )?
                }
            };
            if let Some(installed) = installed {
                match ModuleProcess::spawn(installed, limits.clone()) {
                    Ok(process) => {
                        transport.failures.remove(&module.id);
                        transport.processes.insert(module.id.clone(), process);
                    }
                    Err(error) => {
                        transport
                            .failures
                            .insert(module.id.clone(), error.to_string());
                    }
                }
            }
            definitions.push(definition);
        }

        Self::new(definitions, Box::new(transport)).map_err(RuntimeInventoryError::Manager)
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
        if self.transport.health(&invocation.module_id) != ModuleRuntimeHealth::Ready {
            return Err(ModuleManagerError::Unavailable(
                invocation.module_id.clone(),
            ));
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

    pub fn poll_events(
        &mut self,
        module_id: &str,
    ) -> Result<Vec<ProtocolEnvelope>, ModuleManagerError> {
        let module = self.module(module_id)?;
        if !module.enabled {
            return Err(ModuleManagerError::Disabled(module_id.to_owned()));
        }
        self.transport
            .poll_events(module_id)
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

#[derive(Default)]
struct HostModuleTransport {
    processes: BTreeMap<String, ModuleProcess>,
    failures: BTreeMap<String, String>,
    next_message_id: u64,
}

impl ModuleTransport for HostModuleTransport {
    fn invoke(&mut self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        self.next_message_id = self
            .next_message_id
            .checked_add(1)
            .ok_or_else(|| ModuleTransportError::new("message ID sequence exhausted"))?;
        let envelope = ProtocolEnvelope {
            protocol_version: 1,
            message_id: format!("client:{}:{}", std::process::id(), self.next_message_id),
            module_id: invocation.module_id.clone(),
            organization_id: Some(invocation.organization_id.clone()),
            kind: MessageKind::Command,
            name: invocation.command.clone(),
            timestamp: Utc::now().to_rfc3339_opts(SecondsFormat::Millis, true),
            idempotency_key: Some(invocation.idempotency_key.clone()),
            payload: invocation.payload.clone(),
        };
        let process = self
            .processes
            .get_mut(&invocation.module_id)
            .ok_or_else(|| {
                ModuleTransportError::new(
                    self.failures
                        .get(&invocation.module_id)
                        .cloned()
                        .unwrap_or_else(|| "module process is unavailable".to_owned()),
                )
            })?;
        let response = process
            .invoke(envelope)
            .map_err(|error| ModuleTransportError::new(error.to_string()))?;
        match response.kind {
            MessageKind::Result => Ok(response.payload),
            MessageKind::Error => Err(ModuleTransportError::new(
                "module returned a protocol error response",
            )),
            _ => Err(ModuleTransportError::new(
                "module returned a non-terminal response",
            )),
        }
    }

    fn health(&self, module_id: &str) -> ModuleRuntimeHealth {
        let Some(process) = self.processes.get(module_id) else {
            return ModuleRuntimeHealth::Unavailable;
        };
        match process.health().state {
            HealthState::Starting => ModuleRuntimeHealth::Unavailable,
            HealthState::Ready => ModuleRuntimeHealth::Ready,
            HealthState::Unhealthy => ModuleRuntimeHealth::Unhealthy,
            HealthState::Exited => ModuleRuntimeHealth::Exited,
        }
    }

    fn poll_events(
        &mut self,
        module_id: &str,
    ) -> Result<Vec<ProtocolEnvelope>, ModuleTransportError> {
        let process = self.processes.get_mut(module_id).ok_or_else(|| {
            ModuleTransportError::new(
                self.failures
                    .get(module_id)
                    .cloned()
                    .unwrap_or_else(|| "module process is unavailable".to_owned()),
            )
        })?;
        process
            .events()
            .map_err(|error| ModuleTransportError::new(error.to_string()))
    }

    fn shutdown(&mut self) {
        for process in self.processes.values_mut() {
            let _ = process.shutdown();
        }
    }
}

fn check_client_requirements(
    module: &RuntimeModule,
    client_version: &Version,
    client_capabilities: &BTreeSet<String>,
) -> Result<(), String> {
    let Some(requirements) = &module.client_requirements else {
        return Ok(());
    };
    let version = VersionReq::parse(&requirements.version)
        .map_err(|error| format!("invalid client requirement: {error}"))?;
    if !version.matches(client_version) {
        return Err(format!(
            "client version {client_version} does not satisfy {}",
            requirements.version
        ));
    }
    if let Some(missing) = requirements
        .capabilities
        .iter()
        .find(|capability| !client_capabilities.contains(*capability))
    {
        return Err(format!("client capability `{missing}` is unavailable"));
    }
    Ok(())
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct RuntimeContract {
    schema_version: u32,
    module_id: String,
    version: String,
    commands: Vec<RuntimeCommand>,
}

#[derive(Deserialize)]
struct RuntimeCommand {
    id: String,
}

fn load_runtime_contract(
    installed: &InstalledModule,
    module: &RuntimeModule,
) -> Result<Vec<String>, String> {
    let declared_path = module
        .contract
        .strip_prefix(Path::new(&module.directory))
        .map_err(|_| "contract path is outside the module directory".to_owned())?;
    if declared_path.as_os_str().is_empty()
        || !declared_path
            .components()
            .all(|component| matches!(component, Component::Normal(_)))
    {
        return Err("contract path is unsafe".to_owned());
    }
    let path = installed.version_root().join(declared_path);
    reject_symlink_components(installed.version_root(), declared_path)?;
    let metadata = fs::metadata(&path).map_err(|error| format!("contract metadata: {error}"))?;
    if !metadata.is_file() || metadata.len() > MAX_CONTRACT_BYTES {
        return Err("contract is missing, not a file, or too large".to_owned());
    }
    let canonical = path
        .canonicalize()
        .map_err(|error| format!("contract canonicalization: {error}"))?;
    if !canonical.starts_with(installed.version_root()) {
        return Err("contract escaped the installed version".to_owned());
    }
    let bytes = fs::read(&canonical).map_err(|error| format!("contract read: {error}"))?;
    let contract: RuntimeContract =
        serde_json::from_slice(&bytes).map_err(|error| format!("contract JSON: {error}"))?;
    if contract.schema_version != 1
        || contract.module_id != module.id
        || contract.version != module.version
    {
        return Err("contract identity does not match the runtime registry".to_owned());
    }
    Ok(contract
        .commands
        .into_iter()
        .map(|command| command.id)
        .collect())
}

fn reject_symlink_components(root: &Path, relative: &Path) -> Result<(), String> {
    let mut current = root.to_path_buf();
    for component in relative.components() {
        let Component::Normal(component) = component else {
            return Err("contract path has an unsafe component".to_owned());
        };
        current.push(component);
        let metadata = fs::symlink_metadata(&current)
            .map_err(|error| format!("contract path metadata: {error}"))?;
        if metadata.file_type().is_symlink() {
            return Err("contract path contains a symlink".to_owned());
        }
    }
    Ok(())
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
    #[error("module `{0}` is unavailable")]
    Unavailable(String),
    #[error("command `{command}` is not declared by module `{module_id}`")]
    CommandNotDeclared { module_id: String, command: String },
    #[error(transparent)]
    Transport(#[from] ModuleTransportError),
}

#[derive(Debug, Error)]
pub enum RuntimeInventoryError {
    #[error("invalid core version `{version}`: {source}")]
    InvalidCoreVersion {
        version: String,
        #[source]
        source: semver::Error,
    },
    #[error("invalid client version `{version}`: {source}")]
    InvalidClientVersion {
        version: String,
        #[source]
        source: semver::Error,
    },
    #[error(transparent)]
    Registry(#[from] RegistryError),
    #[error(transparent)]
    Definition(#[from] ModuleDefinitionError),
    #[error(transparent)]
    Manager(ModuleManagerError),
}
