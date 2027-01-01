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
        if (terms.Length == 0)
            throw new InvalidDataException("The component terms are missing.");

        // Consume an optional UTF-8 preamble without letting auto-detection
        // switch to a decoder that silently replaces malformed input.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        using var reader = new StreamReader(terms, utf8, detectEncodingFromByteOrderMarks: false);
        string text;
        try
        {
            text = reader.ReadToEnd();
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("The component terms are not valid text.", error);
        }

        if (string.IsNullOrWhiteSpace(text) || text.Contains('\0'))
            throw new InvalidDataException("The component terms cannot be displayed.");

        string receipt = Path.Combine(dataDirectory, ReceiptName);
        var saved = new FileInfo(receipt);
        if (saved.Exists && saved.LinkTarget is null && saved.Length == SHA256.HashSizeInBytes * 2 &&
            File.ReadAllBytes(receipt).All(b => char.IsAsciiHexDigit((char)b)))
            return true;

        terms.Position = 0;
        string fingerprint = Convert.ToHexString(SHA256.HashData(terms));
        if (!ask(text))
            return false;

        // Also check the path on filesystems that allow replacing an open file.
        if (fingerprint != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(termsFile))))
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
                writer.Write(fingerprint);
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
