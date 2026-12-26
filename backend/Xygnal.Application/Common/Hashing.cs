using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Xygnal.Application.Common;

public static class Hashing
{
    // Uppercase hex SHA-256. Record keys, fingerprints and approval digests are stored in this form, so it must never change.
    public static string Sha256(string value) => Sha256(Encoding.UTF8.GetBytes(value));
    public static string Sha256(byte[] value) => Convert.ToHexString(SHA256.HashData(value));
    public static string Sha256Json<T>(T value) => Sha256(JsonSerializer.SerializeToUtf8Bytes(value));
}
