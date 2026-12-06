using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace BonakMarket.Messaging.Services;

// Version 1: length-prefixed UTF-8 strings with an explicit null marker.
// Preserve the encoding contract across versions; do not normalize JSON.
internal static class MessageContentFingerprint
{
    internal static string Compute(string payload, string headers)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, true))
        {
            writer.Write(payload);
            writer.Write(headers != null);
            if (headers != null)
                writer.Write(headers);
        }

        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }
}
