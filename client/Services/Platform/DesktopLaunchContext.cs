using System.Text;

namespace BelfProctor.Services.Platform;

public sealed class DesktopLaunchContext
{
    private const string Protocol = "BELF-DESKTOP-1";
    private const int MaximumEncodedFieldLength = 16_384;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public DesktopLaunchContext(
        Uri frontendUri,
        Uri serverUri,
        string clientId,
        string encryptionKey)
    {
        ArgumentNullException.ThrowIfNull(frontendUri);
        ArgumentNullException.ThrowIfNull(serverUri);

        FrontendUri = ClientAccessProof.NormalizeOrigin(frontendUri.AbsoluteUri);
        ServerUri = ClientAccessProof.NormalizeOrigin(serverUri.AbsoluteUri);
        if (!SameOrigin(FrontendUri, ServerUri))
            throw new InvalidOperationException("WebUI и API BELF должны использовать один origin.");

        ClientAccessProof.ValidateConfiguration(
            ServerUri.AbsoluteUri,
            clientId,
            encryptionKey);
        ClientId = clientId;
        EncryptionKey = encryptionKey;
    }

    public Uri FrontendUri { get; }
    public Uri ServerUri { get; }
    public string ClientId { get; }
    public string EncryptionKey { get; }

    public void Write(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteLine(Protocol);
        writer.WriteLine(Encode(FrontendUri.AbsoluteUri));
        writer.WriteLine(Encode(ServerUri.AbsoluteUri));
        writer.WriteLine(Encode(ClientId));
        writer.WriteLine(Encode(EncryptionKey));
        writer.Flush();
    }

    public static DesktopLaunchContext Read(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        try
        {
            if (!string.Equals(reader.ReadLine(), Protocol, StringComparison.Ordinal))
                throw new InvalidOperationException();

            var frontend = Decode(ReadField(reader));
            var server = Decode(ReadField(reader));
            var clientId = Decode(ReadField(reader));
            var encryptionKey = Decode(ReadField(reader));
            if (reader.ReadLine() is not null)
                throw new InvalidOperationException();

            return new DesktopLaunchContext(
                new Uri(frontend, UriKind.Absolute),
                new Uri(server, UriKind.Absolute),
                clientId,
                encryptionKey);
        }
        catch (Exception error) when (error is not InvalidOperationException)
        {
            throw new InvalidOperationException("Некорректный контекст запуска BELF Desktop.");
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException("Некорректный контекст запуска BELF Desktop.");
        }
    }

    public override string ToString() =>
        $"BELF Desktop launch context for {FrontendUri.Host} ({ClientId}; secret redacted)";

    private static string ReadField(TextReader reader)
    {
        var value = reader.ReadLine();
        if (string.IsNullOrEmpty(value) || value.Length > MaximumEncodedFieldLength)
            throw new InvalidOperationException();
        return value;
    }

    private static string Encode(string value) =>
        Convert.ToBase64String(StrictUtf8.GetBytes(value));

    private static string Decode(string value) =>
        StrictUtf8.GetString(Convert.FromBase64String(value));

    private static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase)
        && left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase)
        && left.Port == right.Port;
}
