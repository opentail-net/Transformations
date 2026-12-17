using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public class PathTraversalBoundaryTests
{
    [TestCase(".")]
    [TestCase("..")]
    [TestCase("../admin")]
    [TestCase("v2/../admin")]
    [TestCase(@"v2\..\admin")]
    [TestCase("./user")]
    public void AppendUrlSegment_RejectsDotComponents(string segment)
    {
        Assert.Throws<ArgumentException>(() => "https://example.com/v1/users".AppendUrlSegment(segment));
    }

    [Test]
    public void AppendUrlSegment_PreservesSuffixAndEscapesComponents()
    {
        Assert.That("https://example.com/users?x=1#f".AppendUrlSegment("v2", "a?b"),
            Is.EqualTo("https://example.com/users/v2/a%3Fb?x=1#f"));
    }

    [Test]
    public void FindFileRecursive_SkipsAncestorAndExternalDirectoryLinks()
    {
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string search = Path.Combine(root, "search");
        string outside = Path.Combine(root, "outside");
        string ancestorLink = Path.Combine(search, "ancestor");
        try
        {
            Directory.CreateDirectory(search);
            Directory.CreateDirectory(outside);
            Directory.CreateDirectory(Path.Combine(search, "nested"));
            File.WriteAllText(Path.Combine(search, "sentinel.txt"), "inside");
            File.WriteAllText(Path.Combine(search, "nested", "nested.txt"), "inside");
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside");
            try
            {
                Directory.CreateSymbolicLink(ancestorLink, search);
                Directory.CreateSymbolicLink(Path.Combine(search, "external"), outside);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
            {
                Assert.Ignore($"Directory symbolic links are unavailable: {ex.Message}");
            }

            var directory = new DirectoryInfo(search);
            int visits = 0;
            FileInfo? result = directory.FindFileRecursive(file =>
            {
                if (++visits > 20) throw new InvalidOperationException("Directory link cycle detected.");
                return file.Name == "secret.txt";
            });
            Assert.That(result, Is.Null);
            Assert.That(directory.FindFileRecursive(file => file.Name == "nested.txt"), Is.Not.Null);

            // Remove the cycle before testing the pattern overload, so a regression cannot exhaust the stack.
            Directory.Delete(ancestorLink);
            Assert.That(directory.FindFileRecursive("secret.txt"), Is.Null);
            Assert.That(directory.FindFileRecursive("nested.txt"), Is.Not.Null);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
