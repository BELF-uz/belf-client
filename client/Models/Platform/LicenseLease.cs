namespace BelfProctor.Models.Platform;

public sealed record LicenseLease(
    int SchemaVersion,
    string LicenseId,
    string OrganizationId,
    string OrganizationSlug,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset LicenseValidUntil,
    IReadOnlyList<string> Modules)
{
    public bool IsUsable(DateTimeOffset now, string organizationId) =>
        SchemaVersion == 1 && OrganizationId == organizationId &&
        now >= IssuedAt && now <= ExpiresAt && now <= LicenseValidUntil;
}
