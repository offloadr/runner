using Offloadr.Runner.Supervisor.Hosting;
using Offloadr.Runner.Supervisor.Settings;

namespace Offloadr.Runner.Supervisor.Tests;

public class ComponentAgreementTests
{
    private sealed class TemporaryTerms : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
        public string FileName => Path.Combine(_root.FullName, "terms.txt");
        public string Data => Path.Combine(_root.FullName, "user");
        public TemporaryTerms() => File.WriteAllText(FileName, "Example terms");
        public void Dispose() => _root.Delete(recursive: true);
    }

    [Test]
    public void ThePromptGetsTheCompleteTextAndOnlyAcceptanceCreatesAReceipt()
    {
        using var folder = new TemporaryTerms();
        string terms = "Component terms — 第１条\n" + new string('a', 70_000) + "\nLast line.";
        File.WriteAllText(folder.FileName, terms);
        bool Decide(bool accept) => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, text =>
        {
            Assert.That(text, Is.EqualTo(terms));
            return accept;
        });

        Assert.That(Decide(false), Is.False);
        Assert.That(Directory.Exists(folder.Data), Is.False);
        Assert.That(Decide(true), Is.True);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => throw new AssertionException("Unexpected prompt")), Is.True);
    }

    [TestCase("   ")]
    [TestCase("Visible\0Hidden")]
    public void UndisplayableTermsCannotBeAccepted(string terms)
    {
        using var folder = new TemporaryTerms();
        File.WriteAllText(folder.FileName, terms);
        Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName,
            _ => throw new AssertionException("Unexpected prompt")));
        Assert.That(Directory.Exists(folder.Data), Is.False);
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
            Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ =>
            {
                Assert.That(ReplaceTerms, Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
                return false;
            }), Is.False);
            ReplaceTerms();
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ =>
            {
                ReplaceTerms();
                return true;
            }));
        }
        Assert.That(Directory.Exists(folder.Data), Is.False);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => false), Is.False);
    }

    [Test]
    [Platform("Linux")]
    public void AcceptingReplacesALinkWithoutWritingThroughIt()
    {
        using var folder = new TemporaryTerms();
        Directory.CreateDirectory(folder.Data);
        string receipt = Path.Combine(folder.Data, "component-terms.sha256");
        File.CreateSymbolicLink(receipt, folder.FileName);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => true), Is.True);
        Assert.That(File.ReadAllText(folder.FileName), Is.EqualTo("Example terms"));
        Assert.That(new FileInfo(receipt).LinkTarget, Is.Null);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => false), Is.True);
    }

    [Test]
    public void DecliningAnUpdateLeavesTheHandoffForTheNextAcceptedStart()
    {
        using var folder = new TemporaryTerms();
        var paths = new SupervisorPaths(folder.Data);
        UpdateHandoff.Save(paths, runnerWanted: true);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName, _ => false), Is.False);
        Assert.That(File.Exists(paths.ResumeAfterUpdate), Is.True);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName, _ => true), Is.True);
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
            bool Accept(bool choice) => ComponentAgreement.EnsureAccepted(data, terms, _ => choice);
            Assert.Throws<FileNotFoundException>(() => Accept(true));
            File.WriteAllText(terms, "");
            Assert.Throws<InvalidDataException>(() => Accept(true));
            File.WriteAllText(terms, "Version one");
            Assert.That(Accept(false), Is.False);
            Assert.That(Directory.Exists(data), Is.False);
            Assert.That(Accept(true), Is.True);
            Assert.That(ComponentAgreement.EnsureAccepted(data, terms, _ => throw new AssertionException("Unexpected prompt")), Is.True);
            Assert.That(ComponentAgreement.EnsureAccepted(root.FullName, terms, _ => false), Is.False);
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
