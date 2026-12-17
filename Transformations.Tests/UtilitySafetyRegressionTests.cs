using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public class UtilitySafetyRegressionTests
{
    private string root = null!;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "TransformationsSafety_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [TestCase("")]
    [TestCase("child")]
    [TestCase("child/../backup")]
    [TestCase("child/..")]
    public void CopyTo_RejectsSourceAndDescendantsBeforeCreatingAnything(string relative)
    {
        var source = Directory.CreateDirectory(Path.Combine(root, "source"));
        var target = Path.Combine(source.FullName, relative);
        Assert.Throws<ArgumentException>(() => DirectoryInfoHelper.CopyTo(source, target));
        Assert.That(source.GetDirectories(), Is.Empty);
    }

    [Test]
    public void CopyTo_AllowsSiblingWithCommonPrefix()
    {
        var source = Directory.CreateDirectory(Path.Combine(root, "source"));
        File.WriteAllText(Path.Combine(source.FullName, "file.txt"), "content");
        var target = Path.Combine(root, "source-backup");
        DirectoryInfoHelper.CopyTo(source, target);
        Assert.That(File.ReadAllText(Path.Combine(target, "file.txt")), Is.EqualTo("content"));
    }

    [Test]
    public void CopyTo_RejectsDirectoryLinksBeforeCreatingDestination()
    {
        var source = Directory.CreateDirectory(Path.Combine(root, "source"));
        var link = Path.Combine(source.FullName, "loop");
        try
        {
            Directory.CreateSymbolicLink(link, source.FullName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            Assert.Ignore("Directory symbolic links are unavailable on this filesystem.");
        }

        var target = Path.Combine(root, "target");
        Assert.Throws<IOException>(() => DirectoryInfoHelper.CopyTo(source, target));
        Assert.That(Directory.Exists(target), Is.False);
    }

    [Test]
    public void CopyTo_RejectsDestinationAliasIntoSource()
    {
        var source = Directory.CreateDirectory(Path.Combine(root, "source"));
        var alias = Path.Combine(root, "alias");
        try
        {
            Directory.CreateSymbolicLink(alias, source.FullName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            Assert.Ignore("Directory symbolic links are unavailable on this filesystem.");
        }

        Assert.Throws<ArgumentException>(() => DirectoryInfoHelper.CopyTo(source, Path.Combine(alias, "backup")));
        Assert.That(source.GetDirectories(), Is.Empty);
    }
    [Test]
    public void GetFiles_OverlappingPatterns_ReturnsEachFileOnce()
    {
        File.WriteAllText(Path.Combine(root, "customer.txt"), "");
        File.WriteAllText(Path.Combine(root, "other.txt"), "");
        var files = DirectoryInfoHelper.GetFiles(new DirectoryInfo(root), "*.txt", "customer.*");
        Assert.That(files.Select(f => f.Name), Is.EquivalentTo(new[] { "customer.txt", "other.txt" }));
    }

    [TestCase("copy")]
    [TestCase("move")]
    public void BulkFileOperations_RetainEveryFailure(string operation)
    {
        var files = new[] { new FileInfo(Path.Combine(root, "missing1")), new FileInfo(Path.Combine(root, "missing2")) };
        var error = Assert.Throws<AggregateException>(() =>
        {
            if (operation == "copy") FileInfoHelper.CopyTo(files, root);
            else FileInfoHelper.MoveTo(files, root);
        });
        Assert.That(error!.InnerExceptions, Has.Count.EqualTo(2));
    }

    [Test]
    public void Delete_RetainsEveryFailure()
    {
        var files = new[] { new FileInfo(Directory.CreateDirectory(Path.Combine(root, "one")).FullName),
            new FileInfo(Directory.CreateDirectory(Path.Combine(root, "two")).FullName) };
        var error = Assert.Throws<AggregateException>(() => FileInfoHelper.Delete(files));
        Assert.That(error!.InnerExceptions, Has.Count.EqualTo(2));
    }

    [TestCase("Fish & chips with salt and vinegar and more...")]
    [TestCase("A &#xZZ; long string with many more words")]
    [TestCase("A &unterminated long string with many more words")]
    [TestCase("A &broken; then &another long string with more words")]
    public void TruncateSemantic_MalformedReferencesCountAsText(string input)
    {
        var result = input.TruncateSemantic(12);
        Assert.That(result, Does.EndWith("..."));
        Assert.That(result.Length, Is.LessThanOrEqualTo(15));
    }

    [Test]
    public void TruncateSemantic_ValidReferencesRemainWhole()
    {
        Assert.That("Tom &amp; Jerry and friends".TruncateSemantic(6), Does.Contain("&amp;"));
        Assert.That("A &#x26; B and friends".TruncateSemantic(5), Does.Contain("&#x26;"));
    }

    [Test]
    public void Retry_CancellationIsNeverRetried()
    {
        int attempts = 0;
        var error = Assert.Throws<OperationCanceledException>(() => Resilience.Retry(
            () => { attempts++; throw new OperationCanceledException(); }, 3, TimeSpan.Zero));
        Assert.That(error, Is.Not.Null);
        Assert.That(attempts, Is.EqualTo(1));
    }
}