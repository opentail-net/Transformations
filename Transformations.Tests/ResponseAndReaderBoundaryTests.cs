using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public class ResponseAndReaderBoundaryTests
{
    [TestCase("javascript:alert(document.domain)")]
    [TestCase("JaVaScRiPt:alert(1)")]
    [TestCase("data:text/html,hello")]
    [TestCase("file:///etc/passwd")]
    [TestCase("//evil.example/path")]
    [TestCase("/\\evil.example/path")]
    [TestCase(" https://example.com")]
    [TestCase("java\tscript:alert(1)")]
    public void Redirect_RejectsUnsafeDestinationsBeforeWriting(string url)
    {
        foreach (string target in new[] { "_self", "_top", "_blank" })
        {
            var context = new DefaultHttpContext();
            context.Response.Body = new MemoryStream();
            Assert.ThrowsAsync<ArgumentException>(() => ResponseHelper.RedirectAsync(context.Response, url, target));
            Assert.That(context.Response.Headers.ContainsKey("Location"), Is.False);
            Assert.That(context.Response.Body.Length, Is.Zero);
        }
    }

    [TestCase("/local?x=1")]
    [TestCase("relative/path")]
    [TestCase("?page=2")]
    [TestCase("#section")]
    [TestCase("https://example.com/path")]
    [TestCase("http://example.com/")]
    public async Task Redirect_AcceptsRelativeAndHttpDestinations(string url)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        await ResponseHelper.RedirectAsync(context.Response, url);
        Assert.That(context.Response.Headers.Location.ToString(), Is.EqualTo(url));
        await ResponseHelper.RedirectAsync(context.Response, url, "_blank");
        Assert.That(Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()), Does.Contain("window.open"));
    }

    [Test]
    public void DateTimeOffset_PreservesOffsetAndUsesExplicitDateTimePolicy()
    {
        var offset = new DateTimeOffset(2025, 2, 3, 4, 5, 6, TimeSpan.FromHours(5.5));
        var unspecified = new DateTime(2025, 2, 3, 4, 5, 6, DateTimeKind.Unspecified);
        var utc = DateTime.SpecifyKind(unspecified, DateTimeKind.Utc);
        using var table = new DataTable();
        table.Columns.Add("Offset", typeof(DateTimeOffset));
        table.Columns.Add("Unspecified", typeof(DateTime));
        table.Columns.Add("Utc", typeof(DateTime));
        table.Columns.Add("Null", typeof(DateTimeOffset));
        table.Rows.Add(offset, unspecified, utc, DBNull.Value);
        using var reader = table.CreateDataReader();
        Assert.That(reader.Read(), Is.True);
        var result = reader.GetDateTimeOffset("Offset", out bool error);
        Assert.That(error, Is.False);
        Assert.That(result.Offset, Is.EqualTo(offset.Offset));
        Assert.That(result, Is.EqualTo(offset));
        Assert.That(reader.GetDateTimeOffset("Unspecified", out error).Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(error, Is.False);
        Assert.That(reader.GetDateTimeOffset("Utc", out error).UtcDateTime, Is.EqualTo(utc));
        Assert.That(error, Is.False);
        Assert.That(reader.GetDateTimeOffset("Null", offset).Offset, Is.EqualTo(offset.Offset));
        Assert.That(reader.GetDateTimeOffset("Missing", out error), Is.EqualTo(default(DateTimeOffset)));
        Assert.That(error, Is.True);
    }

    [TestCase("https://example.com/path?id=123#details", "id", "123")]
    [TestCase("/path?x=1&x=2#fragment?bad=3", "x", "2")]
    [TestCase("id=abc?def&name=test", "id", "abc?def")]
    [TestCase("?name=Alice%20Smith#ignored", "name", "Alice Smith")]
    public void Query_ExtractsOnlyQueryComponent(string input, string key, string value)
    {
        Assert.That(QueryStringHelper.ParseQueryString(input)[key], Is.EqualTo(value));
    }

    [TestCase("https://example.com/path")]
    [TestCase("https://example.com/path#fragment?x=1")]
    [TestCase("/path")]
    public void Query_FullUrlWithoutQueryIsEmpty(string input)
        => Assert.That(QueryStringHelper.ParseQueryString(input), Is.Empty);

    public class XmlPayload { public string Name { get; set; } = "Alice"; }

    [Test]
    public void Xml_FormattingFollowsOption()
    {
        string compact = TransformationsHelper.ObjectToXml(new XmlPayload(), false);
        string pretty = TransformationsHelper.ObjectToXml(new XmlPayload(), true);
        Assert.That(compact, Does.Not.Contain("\n"));
        Assert.That(pretty, Does.Contain("\n"));
        Assert.That(System.Xml.Linq.XDocument.Parse(compact).ToString(), Is.EqualTo(System.Xml.Linq.XDocument.Parse(pretty).ToString()));
    }

    [Test]
    public void ColumnsExist_EnumeratesOnlyOnce()
    {
        using var table = new DataTable();
        table.Columns.Add("Id");
        table.Columns.Add("Name");
        using var reader = table.CreateDataReader();
        var names = new SinglePassNames();
        Assert.That(reader.ColumnsExist((IEnumerable<string>)names), Is.True);
        Assert.That(names.Enumerations, Is.EqualTo(1));
        Assert.That(reader.ColumnsExist(Array.Empty<string>()), Is.False);
    }

    private sealed class SinglePassNames : IEnumerable<string>
    {
        public int Enumerations { get; private set; }
        public IEnumerator<string> GetEnumerator()
        {
            if (++Enumerations > 1) throw new InvalidOperationException();
            return ((IEnumerable<string>)new[] { "Id", "Name" }).GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
