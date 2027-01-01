using Offloadr.Runner.Supervisor.Settings;

namespace Offloadr.Runner.Supervisor.Tests;

public class ComponentAgreementTests
{
    [Test]
    public void DecliningLeavesTheRunnerStoppedAndChangingTermsRequiresFreshAgreement()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string terms = Path.Combine(root.FullName, "terms.txt");
            string data = Path.Combine(root.FullName, "user");
            bool Accept(bool choice) => ComponentAgreement.EnsureAccepted(data, terms, () => choice);
            Assert.Throws<FileNotFoundException>(() => Accept(true));
            File.WriteAllText(terms, "");
            Assert.Throws<InvalidDataException>(() => Accept(true));
            File.WriteAllText(terms, "Version one");
            Assert.That(Accept(false), Is.False);
            Assert.That(Directory.Exists(data), Is.False);
            Assert.That(Accept(true), Is.True);
            Assert.That(ComponentAgreement.EnsureAccepted(data, terms, () => throw new AssertionException("Unexpected prompt")), Is.True);
            Assert.That(ComponentAgreement.EnsureAccepted(root.FullName, terms, () => false), Is.False);
            File.WriteAllText(terms, "Version two");
            Assert.That(Accept(false), Is.False);
            Assert.That(Accept(false), Is.False);
            Assert.That(Accept(true), Is.True);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
