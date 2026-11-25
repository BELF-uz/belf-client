using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using BelfProctor.Models.Platform;

namespace BelfProctor.Services.Platform;

public sealed class LicenseLeaseStore
{
    private static readonly TimeSpan ClockRollbackTolerance = TimeSpan.FromMinutes(5);
    private readonly string _path;
    private readonly byte[] _entropy;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();

    public LicenseLeaseStore(string clientId, string? storagePath = null)
    {
        var directory = storagePath is null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BELF", "License")
            : Path.GetDirectoryName(Path.GetFullPath(storagePath))!;
        Directory.CreateDirectory(directory);
        _path = storagePath is null ? Path.Combine(directory, "lease.dat") : Path.GetFullPath(storagePath);
        _entropy = SHA256.HashData(Encoding.UTF8.GetBytes($"BELF-LicenseLease-v1:{clientId}"));
    }

    public void Save(LicenseLease lease)
    {
        lock (_gate) WriteState(new LeaseState(lease, lease.IssuedAt));
    }

    public LicenseLease? Load(string organizationId, DateTimeOffset? now = null)
    {
        try
        {
            lock (_gate)
            {
                var state = ReadState();
                if (state is null) return null;
                var observedAt = now ?? DateTimeOffset.UtcNow;
                if (observedAt + ClockRollbackTolerance < state.LastSeenAt) return null;
                if (!state.Lease.IsUsable(observedAt, organizationId)) return null;
                if (observedAt > state.LastSeenAt) WriteState(state with { LastSeenAt = observedAt });
                return state.Lease;
            }
        }
        catch (CryptographicException) { return null; }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    private LeaseState? ReadState()
    {
        if (!File.Exists(_path)) return null;
        var protectedBytes = File.ReadAllBytes(_path);
        var plaintext = ProtectedData.Unprotect(protectedBytes, _entropy, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<LeaseState>(plaintext, _json);
    }

    private void WriteState(LeaseState state)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(state, _json);
        var protectedBytes = ProtectedData.Protect(plaintext, _entropy, DataProtectionScope.CurrentUser);
        var temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, protectedBytes);
        File.Move(temporary, _path, true);
    }

    private sealed record LeaseState(LicenseLease Lease, DateTimeOffset LastSeenAt);
}
