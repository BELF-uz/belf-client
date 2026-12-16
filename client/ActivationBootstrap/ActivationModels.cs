namespace Belf.ActivationBootstrap;

public sealed record ActivationRequest(
    string LicenseKey, string ClientId, string DeviceOwnership,
    string OperatingSystem, string Architecture, string BootstrapVersion);

public sealed record ActivationEnvelope(string Payload, string Signature);

public sealed record ActivationManifest(
    int SchemaVersion, string ActivationId, string OrganizationId, string OrganizationSlug,
    DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, IReadOnlyList<string> Modules,
    IReadOnlyList<ModulePackage> Packages);

public sealed record ModulePackage(
    string ModuleId, string Version, string DownloadUrl, string Sha256, long SizeBytes,
    string FileName, string MinClientVersion, string? MaxClientVersion);

public sealed record StagedActivation(ActivationManifest Manifest, IReadOnlyList<StagedPackage> Packages);
public sealed record StagedPackage(ModulePackage Package, string Path);
public sealed record InstalledModule(string ModuleId, string Version, string Path, string? PreviousVersion);

internal sealed record ModuleIdentity(string Id, string Version);
internal sealed record ModulePointer(string ModuleId, string Version, string? PreviousVersion, DateTimeOffset ActivatedAt);
internal sealed record DisabledModule(string ModuleId, string Version, DateTimeOffset DisabledAt);
