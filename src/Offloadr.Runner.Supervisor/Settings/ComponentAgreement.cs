using System.Security.Cryptography;
using System.Text;

namespace Offloadr.Runner.Supervisor.Settings;

/// <summary>Remember agreement to the shipped component terms only for this user's data folder.</summary>
public static class ComponentAgreement
{
    // Keep the original receipt across updates, including package version and
    // layout changes. Choose a new filename if the agreement adds obligations.
    private const string ReceiptName = "component-terms.sha256";

    public static bool EnsureAccepted(string dataDirectory, string termsFile, Func<string, bool> ask)
    {
        // On Windows keep the installed file open for other readers only. An update
        // cannot replace it while the user is reading it.
        using var terms = new FileStream(termsFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = terms.Length;
        if (length == 0 || length > Array.MaxLength)
            throw new InvalidDataException("The component terms have an invalid size.");

        // Decode and fingerprint a single snapshot. The optional UTF-8
        // preamble is part of the receipt but not the displayed text.
        var snapshot = new byte[length];
        terms.ReadExactly(snapshot);
        ReadOnlySpan<byte> content = snapshot;
        if (content.StartsWith(Encoding.UTF8.Preamble))
            content = content[Encoding.UTF8.Preamble.Length..];

        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("The component terms are not valid text.", error);
        }

        if (string.IsNullOrWhiteSpace(text) || text.Contains('\0'))
            throw new InvalidDataException("The component terms cannot be displayed.");

        string receipt = Path.Combine(dataDirectory, ReceiptName);
        var saved = new FileInfo(receipt);
        const int receiptLength = SHA256.HashSizeInBytes * 2;
        if (saved.Exists && saved.LinkTarget is null && saved.Length == receiptLength)
        {
            byte[] bytes = File.ReadAllBytes(receipt);
            if (bytes.Length == receiptLength && bytes.All(b => char.IsAsciiHexDigit((char)b)))
                return true;
        }

        if (!ask(text))
            return false;

        // Also check the path on filesystems that allow replacing an open file.
        if (!snapshot.AsSpan().SequenceEqual(File.ReadAllBytes(termsFile)))
            throw new InvalidDataException("The component terms changed during review.");

        Directory.CreateDirectory(dataDirectory);
        // Replace the directory entry. Opening an existing receipt for writing
        // could truncate an unrelated file reached through a hard or symbolic link.
        string temporary = Path.Combine(dataDirectory, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(Convert.ToHexString(SHA256.HashData(snapshot)));
            }

            File.Move(temporary, receipt, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        return true;
    }
}
