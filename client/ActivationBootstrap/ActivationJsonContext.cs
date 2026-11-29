using System.Text.Json.Serialization;

namespace Belf.ActivationBootstrap;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(ActivationRequest))]
[JsonSerializable(typeof(ActivationEnvelope))]
[JsonSerializable(typeof(ActivationManifest))]
[JsonSerializable(typeof(ModuleIdentity))]
[JsonSerializable(typeof(ModulePointer))]
[JsonSerializable(typeof(DisabledModule))]
internal partial class ActivationJsonContext : JsonSerializerContext;
