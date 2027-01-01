using System.Security.Cryptography;
using System.Text;

namespace Offloadr.Runner.Supervisor.Settings;

/// <summary>Remember agreement to the shipped component terms only for this user's data folder.</summary>
public static class ComponentAgreement
{
    internal const int MaximumTermsBytes = 1024 * 1024;

    // Bump only for new obligations. The digest identifies the original
    // document, even across package version and formatting changes.
    private const string AgreementRevision = "v1:";

    public static bool EnsureAccepted(string dataDirectory, string termsFile, Func<string, bool> ask)
    {
        // On Windows keep the installed file open for other readers only. An update
        // cannot replace it while the user is reading it.
        using var terms = new FileStream(termsFile, FileMode.Open, FileAccess.Read, FileShare.Read);

        // Decode and fingerprint a single snapshot. The optional UTF-8
        // preamble is part of the receipt but not the displayed text.
        byte[] snapshot = ReadTerms(terms);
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

        string receipt = Path.Combine(dataDirectory, "component-terms.sha256");
        if (HasCurrentReceipt(receipt))
            return true;

        if (!ask(text))
            return false;

        // Also check the path on filesystems that allow replacing an open file.
        using (var installed = File.OpenRead(termsFile))
        {
            if (!snapshot.AsSpan().SequenceEqual(ReadTerms(installed)))
                throw new InvalidDataException("The component terms changed during review.");
        }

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
                writer.Write(AgreementRevision + Convert.ToHexString(SHA256.HashData(snapshot)));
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

    private static bool HasCurrentReceipt(string receipt)
    {
        int length = AgreementRevision.Length + SHA256.HashSizeInBytes * 2;
        var saved = new FileInfo(receipt);
        if (!saved.Exists || saved.LinkTarget is not null || saved.Length != length)
            return false;

        using var file = File.OpenRead(receipt);
        if (file.Length != length)
            return false;

        var bytes = new byte[length];
        file.ReadExactly(bytes);
        string value = Encoding.ASCII.GetString(bytes);
        return value.StartsWith(AgreementRevision, StringComparison.Ordinal) &&
            value[AgreementRevision.Length..].All(char.IsAsciiHexDigit);
    }

    private static byte[] ReadTerms(FileStream file)
    {
        long length = file.Length;
        if (length is 0 or > MaximumTermsBytes)
            throw new InvalidDataException("The component terms have an invalid size.");

        var bytes = new byte[length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
