using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;
using Xunit;

namespace BelfProctor.UnitTests;

public class LicenseLeaseTests
{
    private static LicenseLease Lease(DateTimeOffset issuedAt, DateTimeOffset expiresAt) =>
        new(1, "license", "org-1", "org", issuedAt, expiresAt, expiresAt.AddDays(30),
            ["projects"]);

    [Fact]
    public void IsUsable_AcceptsCurrentMatchingOrganization()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(Lease(now.AddMinutes(-1), now.AddHours(1)).IsUsable(now, "org-1"));
    }

    [Fact]
    public void IsUsable_RejectsExpiredFutureAndWrongOrganization()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(Lease(now.AddDays(-2), now.AddDays(-1)).IsUsable(now, "org-1"));
        Assert.False(Lease(now.AddMinutes(1), now.AddHours(1)).IsUsable(now, "org-1"));
        Assert.False(Lease(now.AddMinutes(-1), now.AddHours(1)).IsUsable(now, "org-2"));
    }

    [Fact]
    public void Store_RejectsClockRollbackAndDifferentClient()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"belf-lease-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "lease.dat");
        try
        {
            var issuedAt = DateTimeOffset.UtcNow;
            var store = new LicenseLeaseStore("client-1", path);
            store.Save(Lease(issuedAt, issuedAt.AddHours(2)));
            Assert.NotNull(store.Load("org-1", issuedAt.AddMinutes(30)));
            Assert.Null(store.Load("org-1", issuedAt.AddMinutes(10)));
            Assert.Null(new LicenseLeaseStore("client-2", path).Load("org-1", issuedAt.AddMinutes(40)));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
