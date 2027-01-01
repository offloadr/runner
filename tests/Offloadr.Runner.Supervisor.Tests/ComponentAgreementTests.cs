using System.Security.Cryptography;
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
    public void Utf8PreambleDoesNotDisableStrictDecoding()
    {
        using var folder = new TemporaryTerms();
        File.WriteAllBytes(folder.FileName, [0xEF, 0xBB, 0xBF, (byte)'A', 0xE2, 0x82]);
        Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName,
            _ => throw new AssertionException("Prompted with malformed text")));
        Assert.That(Directory.Exists(folder.Data), Is.False);

        byte[] withPreamble = [0xEF, 0xBB, 0xBF, (byte)'A', 0xE2, 0x82, 0xAC];
        File.WriteAllBytes(folder.FileName, withPreamble);
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, text =>
        {
            Assert.That(text, Is.EqualTo("A€"));
            return true;
        }), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(folder.Data, "component-terms.sha256")),
            Is.EqualTo("v1:" + Convert.ToHexString(SHA256.HashData(withPreamble))));
    }

    [Test]
    [Platform("Linux")]
    public void RewritingInPlaceDuringReviewLeavesNoReceipt()
    {
        using var folder = new TemporaryTerms();
        Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, text =>
        {
            Assert.That(text, Is.EqualTo("Example terms"));
            File.WriteAllText(folder.FileName, "Changed terms");
            return true;
        }));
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
    public void QuittingBeforeFirstUseLeavesTheHandoffUntouched()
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

    [TestCase("Example terms")]
    [TestCase("Example terms\r\n")]
    public void RestartToUpdateReusesTheDecisionAndPreservesTheOriginalReceipt(string installedText)
    {
        using var folder = new TemporaryTerms();
        var paths = new SupervisorPaths(folder.Data);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName, _ => true), Is.True);
        string receipt = Path.Combine(paths.Data, "component-terms.sha256");
        string accepted = File.ReadAllText(receipt);

        UpdateHandoff.Save(paths, runnerWanted: true);
        File.WriteAllText(folder.FileName, installedText);
        Assert.That(ComponentAgreement.EnsureAccepted(paths.Data, folder.FileName,
            _ => throw new AssertionException("Unexpected prompt on update")), Is.True);
        Assert.That(File.ReadAllText(receipt), Is.EqualTo(accepted));
        Assert.That(UpdateHandoff.TakeResume(paths), Is.True);
        Assert.That(UpdateHandoff.TakeResume(paths), Is.False);
    }

    [Test]
    public void OnlyTheCurrentUsersValidReceiptForThisAgreementIsRemembered()
    {
        using var folder = new TemporaryTerms();
        Directory.CreateDirectory(folder.Data);
        bool Accept(bool choice) => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => choice);
        Assert.That(Accept(false), Is.False);
        foreach (string invalid in new[] { "", "v1:" + new string('A', 63), "v1:" + new string('X', 64) })
        {
            File.WriteAllText(Path.Combine(folder.Data, "component-terms.sha256"), invalid);
            Assert.That(Accept(false), Is.False);
        }
        Assert.That(Accept(true), Is.True);
        Assert.That(Accept(false), Is.True);
        string other = Path.Combine(folder.Data, "other");
        Assert.That(ComponentAgreement.EnsureAccepted(other, folder.FileName, _ => false), Is.False);
    }

    [Test]
    public void EarlierAgreementRevisionRequiresANewDecision()
    {
        using var folder = new TemporaryTerms();
        Directory.CreateDirectory(folder.Data);
        string receipt = Path.Combine(folder.Data, "component-terms.sha256");
        string old = "v0:" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(folder.FileName)));
        File.WriteAllText(receipt, old);
        File.AppendAllText(folder.FileName, "\nAn added obligation.");
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, text =>
        {
            Assert.That(text, Does.Contain("An added obligation."));
            return false;
        }), Is.False);
        Assert.That(File.ReadAllText(receipt), Is.EqualTo(old));
        Assert.That(ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => true), Is.True);
        Assert.That(File.ReadAllText(receipt), Does.StartWith("v1:"));
    }

    [Test]
    public void OversizedTermsAreRejectedBeforeThePrompt()
    {
        using var folder = new TemporaryTerms();
        using (var file = File.OpenWrite(folder.FileName))
            file.SetLength(ComponentAgreement.MaximumTermsBytes + 1L);
        Assert.Throws<InvalidDataException>(() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName,
            _ => throw new AssertionException("Unexpected prompt")));
        Assert.That(Directory.Exists(folder.Data), Is.False);
    }

    [Test]
    public void MissingOrEmptyTermsPreventStartupEvenAfterAcceptance()
    {
        using var folder = new TemporaryTerms();
        bool Accept() => ComponentAgreement.EnsureAccepted(folder.Data, folder.FileName, _ => true);
        Assert.That(Accept(), Is.True);
        File.WriteAllText(folder.FileName, "");
        Assert.Throws<InvalidDataException>(() => Accept());
        File.Delete(folder.FileName);
        Assert.Throws<FileNotFoundException>(() => Accept());
    }
}
