//! Headless core for the BELF desktop WebView client.

mod bridge;
mod config;
mod modules;
mod navigation;

pub use bridge::{
    BridgeConfigError, BridgeError, BridgeErrorCode, BridgeRequest, BridgeResponse, ClientBridge,
};
pub use config::{ClientConfig, ConfigError};
pub use modules::{
    ModuleDefinition, ModuleDefinitionError, ModuleInvocation, ModuleManager, ModuleManagerError,
    ModuleRuntimeHealth, ModuleSummary, ModuleTransport, ModuleTransportError,
};
pub use navigation::NavigationPolicy;
