use std::collections::{BTreeMap, BTreeSet, VecDeque};
use std::fs;
use std::path::{Component, Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, RwLock};
use std::time::{Duration, Instant};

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
    capabilities: BTreeSet<String>,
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
            capabilities: BTreeSet::new(),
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

    pub fn capabilities(&self) -> &BTreeSet<String> {
        &self.capabilities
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
    pub device_id: String,
    pub command: String,
    pub idempotency_key: String,
    pub payload: Value,
}

pub trait ModuleTransport: Send + Sync {
    fn invoke(&self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError>;

    fn health(&self, _module_id: &str) -> ModuleRuntimeHealth {
        ModuleRuntimeHealth::Ready
    }

    fn refresh(
        &self,
        _module_id: &str,
        _start: bool,
    ) -> Result<Option<ModuleRuntimeSnapshot>, ModuleTransportError> {
        Ok(None)
    }

    fn poll_events(&self, _module_id: &str) -> Result<Vec<ProtocolEnvelope>, ModuleTransportError> {
        Ok(Vec::new())
    }

    fn shutdown(&self) {}
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "kebab-case")]
pub enum ModuleRuntimeHealth {
    Ready,
    Unhealthy,
    Exited,
    Unavailable,
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ModuleRuntimeSnapshot {
    pub version: String,
    pub enabled: bool,
    pub commands: BTreeSet<String>,
    pub capabilities: BTreeSet<String>,
    pub health: ModuleRuntimeHealth,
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
    #[serde(skip_serializing_if = "Vec::is_empty")]
    pub capabilities: Vec<String>,
}

pub struct ModuleManager {
    modules: RwLock<BTreeMap<String, ModuleDefinition>>,
    transport: Box<dyn ModuleTransport>,
    pending_events: Mutex<BTreeMap<String, VecDeque<ProtocolEnvelope>>>,
    shutting_down: AtomicBool,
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
        Ok(Self {
            modules: RwLock::new(modules),
            transport,
            pending_events: Mutex::new(BTreeMap::new()),
            shutting_down: AtomicBool::new(false),
        })
    }

    pub fn start_enabled(
        registry_path: &Path,
        modules_root: &Path,
        core_version: &str,
        client_version: &str,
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
        let mut module_ids = BTreeSet::new();

        for unavailable in registry.unavailable {
            module_ids.insert(unavailable.id.clone());
            definitions.push(ModuleDefinition::new(
                unavailable.id,
                unavailable.version,
                true,
                std::iter::empty::<&str>(),
            )?);
        }

        for module in registry.modules {
            module_ids.insert(module.id.clone());
            definitions.push(ModuleDefinition::new(
                module.id,
                module.version,
                true,
                std::iter::empty::<&str>(),
            )?);
        }

        let transport = HostModuleTransport::new(
            registry_path.to_path_buf(),
            modules_root.to_path_buf(),
            core_version,
            client_version,
            limits,
            module_ids,
        );
        Self::new(definitions, Box::new(transport)).map_err(RuntimeInventoryError::Manager)
    }

    pub fn list(&self) -> Vec<ModuleSummary> {
        for module_id in self.module_ids() {
            let _ = self.refresh_module(&module_id, false);
        }
        self.modules
            .read()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .values()
            .map(|module| ModuleSummary {
                id: module.id.clone(),
                version: module.version.clone(),
                enabled: module.enabled,
                capabilities: module.capabilities.iter().cloned().collect(),
            })
            .collect()
    }

    pub fn health(&self, module_id: &str) -> Result<ModuleRuntimeHealth, ModuleManagerError> {
        if !self.shutting_down.load(Ordering::Acquire) {
            self.refresh_module(module_id, true)?;
        }
        let module = self.module(module_id)?;
        if !module.enabled {
            return Ok(ModuleRuntimeHealth::Unavailable);
        }
        Ok(self.transport.health(module_id))
    }

    pub fn invoke(&self, invocation: &ModuleInvocation) -> Result<Value, ModuleManagerError> {
        self.refresh_module(&invocation.module_id, true)?;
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

    pub fn ensure_enabled(&self, module_id: &str) -> Result<(), ModuleManagerError> {
        self.refresh_module(module_id, false)?;
        let module = self.module(module_id)?;
        if module.enabled {
            Ok(())
        } else {
            Err(ModuleManagerError::Disabled(module_id.to_owned()))
        }
    }

    pub fn poll_events(
        &self,
        module_id: &str,
    ) -> Result<Vec<ProtocolEnvelope>, ModuleManagerError> {
        let module = self.module(module_id)?;
        if !module.enabled {
            return Err(ModuleManagerError::Disabled(module_id.to_owned()));
        }
        let mut events = self.drain_events(module_id);
        events.extend(
            self.transport
                .poll_events(module_id)
                .map_err(ModuleManagerError::Transport)?,
        );
        Ok(events)
    }

    pub fn supervise_module(&self, module_id: &str) -> Result<(), ModuleManagerError> {
        if self.shutting_down.load(Ordering::Acquire) {
            return Ok(());
        }
        self.refresh_module(module_id, true)?;
        let events = self
            .transport
            .poll_events(module_id)
            .map_err(ModuleManagerError::Transport)?;
        if !events.is_empty() {
            let mut pending = self
                .pending_events
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            pending
                .entry(module_id.to_owned())
                .or_default()
                .extend(events);
        }
        Ok(())
    }

    pub fn drain_events(&self, module_id: &str) -> Vec<ProtocolEnvelope> {
        self.pending_events
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .remove(module_id)
            .map(VecDeque::into_iter)
            .into_iter()
            .flatten()
            .collect()
    }

    pub fn module_ids(&self) -> Vec<String> {
        self.modules
            .read()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .keys()
            .cloned()
            .collect()
    }

    pub fn is_shutting_down(&self) -> bool {
        self.shutting_down.load(Ordering::Acquire)
    }

    pub fn shutdown(&self) {
        if !self.shutting_down.swap(true, Ordering::AcqRel) {
            self.transport.shutdown();
        }
    }

    fn refresh_module(&self, module_id: &str, start: bool) -> Result<(), ModuleManagerError> {
        self.module(module_id)?;
        let Some(snapshot) = self
            .transport
            .refresh(module_id, start)
            .map_err(ModuleManagerError::Transport)?
        else {
            return Ok(());
        };
        let mut modules = self
            .modules
            .write()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        let module = modules
            .get_mut(module_id)
            .ok_or_else(|| ModuleManagerError::UnknownModule(module_id.to_owned()))?;
        module.version = snapshot.version;
        module.enabled = snapshot.enabled;
        module.commands = snapshot.commands;
        module.capabilities = snapshot.capabilities;
        Ok(())
    }

    fn module(&self, module_id: &str) -> Result<ModuleDefinition, ModuleManagerError> {
        self.modules
            .read()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .get(module_id)
            .cloned()
            .ok_or_else(|| ModuleManagerError::UnknownModule(module_id.to_owned()))
    }
}

struct HostModuleTransport {
    registry_path: PathBuf,
    modules_root: PathBuf,
    core_version: Version,
    client_version: Version,
    limits: HostLimits,
    slots: BTreeMap<String, Arc<Mutex<HostModuleSlot>>>,
}

struct HostModuleSlot {
    process: Option<ModuleProcess>,
    installed_identity: Option<(String, [u8; 32])>,
    failure: Option<String>,
    health: ModuleRuntimeHealth,
    queued_events: VecDeque<ProtocolEnvelope>,
    next_message_id: u64,
    restart_attempts: u32,
    retry_at: Instant,
}

impl Default for HostModuleSlot {
    fn default() -> Self {
        Self {
            process: None,
            installed_identity: None,
            failure: None,
            health: ModuleRuntimeHealth::Unavailable,
            queued_events: VecDeque::new(),
            next_message_id: 0,
            restart_attempts: 0,
            retry_at: Instant::now(),
        }
    }
}

impl HostModuleTransport {
    fn new(
        registry_path: PathBuf,
        modules_root: PathBuf,
        core_version: Version,
        client_version: Version,
        limits: HostLimits,
        module_ids: BTreeSet<String>,
    ) -> Self {
        Self {
            registry_path,
            modules_root,
            core_version,
            client_version,
            limits,
            slots: module_ids
                .into_iter()
                .map(|id| (id, Arc::new(Mutex::new(HostModuleSlot::default()))))
                .collect(),
        }
    }

    fn slot(&self, module_id: &str) -> Result<&Arc<Mutex<HostModuleSlot>>, ModuleTransportError> {
        self.slots
            .get(module_id)
            .ok_or_else(|| ModuleTransportError::new("module runtime slot is unavailable"))
    }

    fn stop_process(slot: &mut HostModuleSlot) {
        if let Some(mut process) = slot.process.take() {
            let _ = process.shutdown();
        }
    }

    fn schedule_restart(slot: &mut HostModuleSlot) {
        slot.restart_attempts = slot.restart_attempts.saturating_add(1);
        let exponent = slot.restart_attempts.min(7);
        let millis = 100_u64.saturating_mul(1_u64 << exponent);
        slot.retry_at = Instant::now() + Duration::from_millis(millis.min(30_000));
    }

    fn current_descriptor(&self, module_id: &str) -> Result<RuntimeModule, String> {
        let registry = RuntimeRegistry::load(&self.registry_path, &self.core_version)
            .map_err(|error| error.to_string())?;
        if let Some(unavailable) = registry
            .unavailable
            .into_iter()
            .find(|module| module.id == module_id)
        {
            return Err(format!("registry compatibility: {:?}", unavailable.reason));
        }
        registry
            .modules
            .into_iter()
            .find(|module| module.id == module_id)
            .ok_or_else(|| "module is absent from the runtime registry".to_owned())
    }

    fn snapshot(
        module: &RuntimeModule,
        enabled: bool,
        commands: Vec<String>,
        capabilities: Vec<String>,
        health: ModuleRuntimeHealth,
    ) -> ModuleRuntimeSnapshot {
        ModuleRuntimeSnapshot {
            version: module.version.clone(),
            enabled,
            commands: commands.into_iter().collect(),
            capabilities: capabilities.into_iter().collect(),
            health,
        }
    }
}

impl ModuleTransport for HostModuleTransport {
    fn invoke(&self, invocation: &ModuleInvocation) -> Result<Value, ModuleTransportError> {
        let mut slot = self
            .slot(&invocation.module_id)?
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        slot.next_message_id = slot
            .next_message_id
            .checked_add(1)
            .ok_or_else(|| ModuleTransportError::new("message ID sequence exhausted"))?;
        let envelope = ProtocolEnvelope {
            protocol_version: 1,
            message_id: format!("client:{}:{}", std::process::id(), slot.next_message_id),
            module_id: invocation.module_id.clone(),
            organization_id: Some(invocation.organization_id.clone()),
            device_id: Some(invocation.device_id.clone()),
            kind: MessageKind::Command,
            name: invocation.command.clone(),
            timestamp: Utc::now().to_rfc3339_opts(SecondsFormat::Millis, true),
            idempotency_key: Some(invocation.idempotency_key.clone()),
            payload: invocation.payload.clone(),
        };
        let diagnostic = slot
            .failure
            .clone()
            .unwrap_or_else(|| "module process is unavailable".to_owned());
        let process = slot
            .process
            .as_mut()
            .ok_or_else(|| ModuleTransportError::new(diagnostic))?;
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
        let Ok(slot) = self.slot(module_id) else {
            return ModuleRuntimeHealth::Unavailable;
        };
        slot.lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .health
    }

    fn refresh(
        &self,
        module_id: &str,
        start: bool,
    ) -> Result<Option<ModuleRuntimeSnapshot>, ModuleTransportError> {
        let mut slot = self
            .slot(module_id)?
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        let module = match self.current_descriptor(module_id) {
            Ok(module) => module,
            Err(reason) => {
                Self::stop_process(&mut slot);
                slot.installed_identity = None;
                slot.failure = Some(reason);
                slot.health = ModuleRuntimeHealth::Unavailable;
                return Ok(None);
            }
        };
        let capabilities = match check_client_requirements(&module, &self.client_version) {
            Ok(capabilities) => capabilities,
            Err(reason) => {
                Self::stop_process(&mut slot);
                slot.installed_identity = None;
                slot.failure = Some(reason);
                slot.health = ModuleRuntimeHealth::Unavailable;
                return Ok(Some(Self::snapshot(
                    &module,
                    true,
                    Vec::new(),
                    Vec::new(),
                    slot.health,
                )));
            }
        };
        let installed = match InstalledModule::resolve(&self.modules_root, &module) {
            Ok(installed) => installed,
            Err(InstallError::Disabled(_)) => {
                Self::stop_process(&mut slot);
                slot.installed_identity = None;
                slot.failure = None;
                slot.health = ModuleRuntimeHealth::Unavailable;
                return Ok(Some(Self::snapshot(
                    &module,
                    false,
                    Vec::new(),
                    Vec::new(),
                    slot.health,
                )));
            }
            Err(error) => {
                Self::stop_process(&mut slot);
                slot.installed_identity = None;
                slot.failure = Some(error.to_string());
                slot.health = ModuleRuntimeHealth::Unavailable;
                return Ok(Some(Self::snapshot(
                    &module,
                    true,
                    Vec::new(),
                    Vec::new(),
                    slot.health,
                )));
            }
        };
        let commands = match load_runtime_contract(&installed, &module) {
            Ok(commands) => commands,
            Err(reason) => {
                Self::stop_process(&mut slot);
                slot.installed_identity = None;
                slot.failure = Some(reason);
                slot.health = ModuleRuntimeHealth::Unavailable;
                return Ok(Some(Self::snapshot(
                    &module,
                    true,
                    Vec::new(),
                    Vec::new(),
                    slot.health,
                )));
            }
        };
        let identity = (module.version.clone(), *installed.executable_sha256());
        if slot.installed_identity.as_ref() != Some(&identity) {
            Self::stop_process(&mut slot);
            slot.installed_identity = Some(identity.clone());
            slot.restart_attempts = 0;
            slot.retry_at = Instant::now();
        }

        if slot.process.is_some() {
            let (events, process_state) = {
                let process = slot.process.as_mut().expect("process presence was checked");
                let events = process.events();
                (events, process.health().state)
            };
            match events {
                Ok(events) => slot.queued_events.extend(events),
                Err(error) => {
                    slot.failure = Some(error.to_string());
                    slot.health = match process_state {
                        HealthState::Exited => ModuleRuntimeHealth::Exited,
                        _ => ModuleRuntimeHealth::Unhealthy,
                    };
                }
            }
            if !matches!(process_state, HealthState::Ready) {
                slot.health = match process_state {
                    HealthState::Exited => ModuleRuntimeHealth::Exited,
                    _ => ModuleRuntimeHealth::Unhealthy,
                };
                Self::stop_process(&mut slot);
                Self::schedule_restart(&mut slot);
            }
        }

        if start && slot.process.is_none() && Instant::now() >= slot.retry_at {
            match ModuleProcess::spawn(installed, self.limits.clone()) {
                Ok(process) => {
                    slot.process = Some(process);
                    slot.installed_identity = Some(identity);
                    slot.failure = None;
                    slot.health = ModuleRuntimeHealth::Ready;
                    slot.restart_attempts = 0;
                }
                Err(error) => {
                    slot.failure = Some(error.to_string());
                    slot.health = ModuleRuntimeHealth::Unhealthy;
                    Self::schedule_restart(&mut slot);
                }
            }
        } else if slot.process.is_none() && slot.failure.is_none() && slot.restart_attempts == 0 {
            slot.health = ModuleRuntimeHealth::Unavailable;
        }

        let projected_capabilities = if slot.health == ModuleRuntimeHealth::Ready {
            capabilities
        } else {
            Vec::new()
        };
        Ok(Some(Self::snapshot(
            &module,
            true,
            commands,
            projected_capabilities,
            slot.health,
        )))
    }

    fn poll_events(&self, module_id: &str) -> Result<Vec<ProtocolEnvelope>, ModuleTransportError> {
        let mut slot = self
            .slot(module_id)?
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        if let Some(process) = slot.process.as_mut() {
            let events = process
                .events()
                .map_err(|error| ModuleTransportError::new(error.to_string()))?;
            slot.queued_events.extend(events);
        }
        Ok(slot.queued_events.drain(..).collect())
    }

    fn shutdown(&self) {
        for slot in self.slots.values() {
            let mut slot = slot
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            Self::stop_process(&mut slot);
            slot.installed_identity = None;
            slot.health = ModuleRuntimeHealth::Exited;
        }
    }
}

fn check_client_requirements(
    module: &RuntimeModule,
    client_version: &Version,
) -> Result<Vec<String>, String> {
    let Some(requirements) = &module.client_requirements else {
        return Ok(Vec::new());
    };
    let version = VersionReq::parse(&requirements.version)
        .map_err(|error| format!("invalid client requirement: {error}"))?;
    if !version.matches(client_version) {
        return Err(format!(
            "client version {client_version} does not satisfy {}",
            requirements.version
        ));
    }
    let prefix = format!("{}.", module.id);
    for capability in &requirements.capabilities {
        let Some(local) = capability.strip_prefix(&prefix) else {
            return Err(format!(
                "client capability `{capability}` is outside the module namespace"
            ));
        };
        if local.contains('.') || !is_canonical_module_id(local) {
            return Err(format!("client capability `{capability}` is invalid"));
        }
    }
    Ok(requirements.capabilities.clone())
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
