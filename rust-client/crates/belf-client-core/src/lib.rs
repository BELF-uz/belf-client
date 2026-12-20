//! Headless core for the BELF desktop WebView client.

pub use belf_module_host::HostLimits;

mod authorization;
mod bridge;
mod config;
mod modules;
mod navigation;

pub use authorization::{AuthorizationContext, AuthorizationContextError};
pub use bridge::{
    BridgeConfigError, BridgeError, BridgeErrorCode, BridgeRequest, BridgeResponse, ClientBridge,
};
pub use config::{ClientConfig, ConfigError};
pub use modules::{
    ModuleDefinition, ModuleDefinitionError, ModuleInvocation, ModuleManager, ModuleManagerError,
    ModuleRuntimeHealth, ModuleSummary, ModuleTransport, ModuleTransportError,
    RuntimeInventoryError,
};
pub use navigation::NavigationPolicy;
