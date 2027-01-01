using System.Security.Cryptography;

namespace Offloadr.Runner.Supervisor.Settings;

/// <summary>Remember agreement to the shipped component terms only for this user's data folder.</summary>
public static class ComponentAgreement
{
    public static bool EnsureAccepted(string dataDirectory, string termsFile, Func<bool> ask)
    {
        string receipt = Path.Combine(dataDirectory, "component-terms.sha256");
        var saved = new FileInfo(receipt);
        string? previous = saved.Exists && saved.LinkTarget is null && saved.Length == SHA256.HashSizeInBytes * 2
            ? File.ReadAllText(receipt)
            : null;

        // On Windows keep the installed file open for other readers only. An update
        // cannot replace it between hashing and either acceptance decision.
        using var terms = new FileStream(termsFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (terms.Length == 0)
            throw new InvalidDataException("The component terms are missing.");

        string fingerprint = Convert.ToHexString(SHA256.HashData(terms));
        if (previous == fingerprint)
            return true;

        if (!ask())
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
