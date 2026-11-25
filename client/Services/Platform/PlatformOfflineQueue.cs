using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using BelfProctor.Models.Platform;
using Microsoft.Data.Sqlite;

namespace BelfProctor.Services.Platform;

public sealed class PlatformOfflineQueue
{
    private readonly string _connectionString;
    private readonly byte[] _key;

    public PlatformOfflineQueue(string clientId, string encryptionKey)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BELF",
            "Platform");
        Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "offline.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
        _key = SHA256.HashData(Encoding.UTF8.GetBytes($"{clientId}\0{encryptionKey}"));
        Initialize();
    }

    private void Initialize()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS pending_chat_message (
              id TEXT PRIMARY KEY,
              created_at TEXT NOT NULL,
              nonce BLOB NOT NULL,
              ciphertext BLOB NOT NULL,
              tag BLOB NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public void Enqueue(PendingChatMessage message)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(message);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        var associatedData = Encoding.UTF8.GetBytes(message.ClientMessageId.ToString("D"));
        using (var aes = new AesGcm(_key, tag.Length))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO pending_chat_message(id, created_at, nonce, ciphertext, tag)
            VALUES ($id, $createdAt, $nonce, $ciphertext, $tag);
            """;
        command.Parameters.AddWithValue("$id", message.ClientMessageId.ToString("D"));
        command.Parameters.AddWithValue("$createdAt", message.CreatedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$nonce", nonce);
        command.Parameters.AddWithValue("$ciphertext", ciphertext);
        command.Parameters.AddWithValue("$tag", tag);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<PendingChatMessage> Load(int limit = 100)
    {
        var result = new List<PendingChatMessage>();
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, nonce, ciphertext, tag
            FROM pending_chat_message ORDER BY created_at ASC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = Guid.Parse(reader.GetString(0));
            var nonce = (byte[])reader[1];
            var ciphertext = (byte[])reader[2];
            var tag = (byte[])reader[3];
            var plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(_key, tag.Length);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Encoding.UTF8.GetBytes(id.ToString("D")));
            var message = JsonSerializer.Deserialize<PendingChatMessage>(plaintext);
            if (message is not null) result.Add(message);
        }
        return result;
    }

    public void Remove(Guid clientMessageId)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM pending_chat_message WHERE id = $id";
        command.Parameters.AddWithValue("$id", clientMessageId.ToString("D"));
        command.ExecuteNonQuery();
    }
}
