using System.Security.Cryptography;

namespace Offloadr.Runner.Supervisor.Settings;

/// <summary>Remember agreement to the shipped component terms only for this user's data folder.</summary>
public static class ComponentAgreement
{
    public static bool EnsureAccepted(string dataDirectory, string termsFile, Func<bool> ask)
    {
        byte[] terms = File.ReadAllBytes(termsFile);
        if (terms.Length == 0)
            throw new InvalidDataException("The component terms are missing.");

        string fingerprint = Convert.ToHexString(SHA256.HashData(terms));
        string receipt = Path.Combine(dataDirectory, "component-terms.sha256");
        if (File.Exists(receipt) && File.ReadAllText(receipt) == fingerprint)
            return true;

        if (!ask())
            return false;

        Directory.CreateDirectory(dataDirectory);
        File.WriteAllText(receipt, fingerprint);
        return true;
    }
}
