using System.Security.Cryptography;
using System.Text;

namespace EdwinCraft.Networking;

/// <summary>
/// The key pair that proves a player's name. A server remembers which public key came first under a name and lets nobody
/// else use it; the client answers the server's random challenge with a signature, so neither the private key nor anything
/// that could be replayed crosses the network. One key per installation, used for every server and name. It does not
/// encrypt or sign the traffic that follows.
/// </summary>
public sealed class ClientIdentity : IDisposable
{
    public const string FileName = "player-key.pem";
    /// <summary>Size of a public key (both coordinates of a P-256 point) and of a signature on the wire.</summary>
    public const int PublicKeyBytes = 64, SignatureBytes = 64;
    /// <summary>Size of a server's challenge.</summary>
    public const int ChallengeBytes = 32;

    // Keeps a signature for a join from meaning anything else, should the key ever sign other things.
    private static readonly byte[] Purpose = "EdwinCraft join 1\0"u8.ToArray();

    private readonly ECDsa _key;

    private ClientIdentity(ECDsa key)
    {
        _key = key;
        var point = key.ExportParameters(false).Q;
        PublicKey = [.. point.X!, .. point.Y!];
    }

    public byte[] PublicKey { get; }

    /// <summary>Short text for the key, see <see cref="KeyId"/>.</summary>
    public string Id => KeyId(PublicKey);

    /// <summary>A new key that lives as long as this object.</summary>
    public static ClientIdentity Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>
    /// Reads the key file, or writes one with a new key when there is none. A file that cannot be read is an error and stays
    /// as it is: a new key in its place would lose the player's names on every server.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read or written.</exception>
    /// <exception cref="InvalidDataException">The file holds no usable key.</exception>
    public static ClientIdentity LoadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            var created = Create();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temp = $"{path}.{Guid.NewGuid():N}.tmp";
            var access = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) access.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var writer = new StreamWriter(temp, access)) writer.Write(created._key.ExportPkcs8PrivateKeyPem());
            try
            {
                File.Move(temp, path, overwrite: false);
                return created;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another game started at the same moment and was faster: use its key.
                File.Delete(temp);
                created.Dispose();
            }
        }
        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(File.ReadAllText(path));
            if (key.KeySize != 256) throw new CryptographicException("not a P-256 key");
            using var probe = FromPublicKey(new ClientIdentity(key).PublicKey);
            return new ClientIdentity(key);
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or ArgumentException)
        {
            key.Dispose();
            throw new InvalidDataException($"{path} is not a usable player key: {e.Message}", e);
        }
    }

    /// <summary>Signs a server's challenge for joining under <paramref name="name"/>.</summary>
    public byte[] Sign(ReadOnlySpan<byte> challenge, string name) => _key.SignData(Message(challenge, name), HashAlgorithmName.SHA256);

    /// <summary>Whether the owner of <paramref name="publicKey"/> signed this challenge for this name; false for anything malformed.</summary>
    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> challenge, string name, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeyBytes || signature.Length != SignatureBytes) return false;
        try
        {
            using var key = FromPublicKey(publicKey);
            return key.VerifyData(Message(challenge, name), signature, HashAlgorithmName.SHA256);
        }
        // Not a point on the curve; Windows says for that that it does not support the curve.
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { return false; }
    }

    /// <summary>What servers store and log for a key: the start of its SHA-256 hash in hex, 128 bits.</summary>
    public static string KeyId(ReadOnlySpan<byte> publicKey) => Convert.ToHexStringLower(SHA256.HashData(publicKey).AsSpan(0, 16));

    private static ECDsa FromPublicKey(ReadOnlySpan<byte> publicKey) => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = publicKey[..32].ToArray(), Y = publicKey[32..].ToArray() },
    });

    private static byte[] Message(ReadOnlySpan<byte> challenge, string name) => [.. Purpose, .. challenge, .. Encoding.UTF8.GetBytes(name)];

    public void Dispose() => _key.Dispose();
}
