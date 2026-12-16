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
        byte[] plaintext;
        if (OperatingSystem.IsWindows())
        {
            plaintext = ProtectedData.Unprotect(protectedBytes, _entropy, DataProtectionScope.CurrentUser);
        }
        else
        {
            if (protectedBytes.Length < 1 + 12 + 16 || protectedBytes[0] != 1)
                throw new CryptographicException("Unsupported lease protection format.");
            var nonce = protectedBytes.AsSpan(1, 12);
            var tag = protectedBytes.AsSpan(13, 16);
            var ciphertext = protectedBytes.AsSpan(29);
            plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(GetPortableKey(), tag.Length);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, _entropy);
        }
        return JsonSerializer.Deserialize<LeaseState>(plaintext, _json);
    }

    private void WriteState(LeaseState state)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(state, _json);
        byte[] protectedBytes;
        if (OperatingSystem.IsWindows())
        {
            protectedBytes = ProtectedData.Protect(plaintext, _entropy, DataProtectionScope.CurrentUser);
        }
        else
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(GetPortableKey(), tag.Length);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, _entropy);
            protectedBytes = [1, .. nonce, .. tag, .. ciphertext];
        }
        var temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, protectedBytes);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, _path, true);
    }

    private byte[] GetPortableKey() => SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{Convert.ToHexString(_entropy)}\0{Environment.UserName}\0{Environment.MachineName}"));

    private sealed record LeaseState(LicenseLease Lease, DateTimeOffset LastSeenAt);
}
