using Offloadr.Runner.Supervisor.Settings;

namespace Offloadr.Runner.Supervisor.Tests;

public class ComponentAgreementTests
{
    [Test]
    public void MissingNotepadAllowsReviewInTheRegisteredViewerAndASeparateDecision()
    {
        using var folder = new TemporaryTerms();
        bool Review() => ComponentTermsViewer.TryOpen(folder.FileName, viewer =>
        {
            if (!viewer.UseShellExecute)
                throw new System.ComponentModel.Win32Exception(2);
            Assert.That(File.ReadAllText(viewer.FileName), Is.EqualTo("Example terms"));
            return true;
        });

        Assert.That(ComponentTermsViewer.TryOpen(folder.FileName, _ => throw new System.ComponentModel.Win32Exception(2)), Is.False);
        Assert.That(Review(), Is.True);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => false), Is.False);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => true), Is.True);
    }

    private sealed class TemporaryTerms : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
        public string FileName => Path.Combine(_root.FullName, "terms.txt");
        public string Data => Path.Combine(_root.FullName, "user");
        public TemporaryTerms() => File.WriteAllText(FileName, "Example terms");
        public void Dispose() => _root.Delete(recursive: true);
    }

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
