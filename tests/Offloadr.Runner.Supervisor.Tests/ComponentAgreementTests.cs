using Offloadr.Runner.Supervisor.Hosting;
using Offloadr.Runner.Supervisor.Settings;

namespace Offloadr.Runner.Supervisor.Tests;

public class ComponentAgreementTests
{
    [Test]
    public void MissingNotepadAllowsReviewInTheRegisteredViewerAndASeparateDecision()
    {
        using var folder = new TemporaryTerms();
        bool Decide(bool accept)
        {
            int attempts = 0;
            bool opened = ComponentTermsViewer.TryOpen(folder.FileName, viewer =>
            {
                attempts++;
                if (!viewer.UseShellExecute)
                    throw new System.ComponentModel.Win32Exception(2);
                Assert.That(File.ReadAllText(viewer.FileName), Is.EqualTo("Example terms"));
                return true;
            });
            Assert.That(opened, Is.True);
            Assert.That(attempts, Is.EqualTo(2));
            return accept;
        }

        Assert.That(ComponentTermsViewer.TryOpen(folder.FileName, _ => throw new System.ComponentModel.Win32Exception(2)), Is.False);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => Decide(false)), Is.False);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => Decide(true)), Is.True);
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
    public void ReplacingTermsDuringReviewCannotRecordStaleAgreement()
    {
        using var folder = new TemporaryTerms();
        string update = folder.FileName + ".new";
        File.WriteAllText(update, "Replacement terms");
        void ReplaceTerms() => File.Move(update, folder.FileName, overwrite: true);
        if (OperatingSystem.IsWindows())
        {
            Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () =>
            {
                Assert.That(ReplaceTerms, Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
                return false;
            }), Is.False);
            ReplaceTerms();
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () =>
            {
                ReplaceTerms();
                return true;
            }));
        }
        Assert.That(Directory.Exists(folder.Data), Is.False);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => false), Is.False);
    }

    [Test]
    [Platform("Linux")]
    public void AcceptingReplacesALinkWithoutWritingThroughIt()
    {
        using var folder = new TemporaryTerms();
        Directory.CreateDirectory(folder.Data);
        string receipt = Path.Combine(folder.Data, "component-terms.sha256");
        File.CreateSymbolicLink(receipt, folder.FileName);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => true), Is.True);
        Assert.That(File.ReadAllText(folder.FileName), Is.EqualTo("Example terms"));
        Assert.That(new FileInfo(receipt).LinkTarget, Is.Null);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, () => false), Is.True);
    }

    [Test]
    public void DecliningAnUpdateLeavesTheHandoffForTheNextAcceptedStart()
    {
        using var folder = new TemporaryTerms();
        var paths = new SupervisorPaths(folder.Data);
        UpdateHandoff.Save(paths, runnerWanted: true);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName, () => false), Is.False);
        Assert.That(File.Exists(paths.ResumeAfterUpdate), Is.True);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName, () => true), Is.True);
        Assert.That(UpdateHandoff.TakeResume(paths), Is.True);
        Assert.That(UpdateHandoff.TakeResume(paths), Is.False);
    }

    [Test]
    public void DecliningSkipsStartupAndChangingTermsRequiresFreshAgreement()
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
