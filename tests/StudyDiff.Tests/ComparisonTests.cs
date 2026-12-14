using StudyDiff.Core;
using Xunit;

namespace StudyDiff.Tests;

public class ComparisonTests
{
    static Unit U(string title, string? text = null, string? style = null) =>
        new(title, [new("Paragraph", text ?? title)], style);

    [Theory]
    [InlineData("2.50", "2.05", "Modified")]
    [InlineData("deploy", "do not deploy", "Modified")]
    [InlineData("résumé", "re\u0301sume\u0301", "Unchanged")]
    [InlineData("first\u00a0second", "first \n second", "Unchanged")]
    public void TextClassification(string a, string b, string kind)
    {
        var change = Assert.Single(
            Comparison.Compare([U("Rule", "Current rule " + a)], [U("Rule", "Current rule " + b)])
        );
        Assert.Equal(kind, change.Kind);
    }

    [Fact]
    public void Empty() => Assert.Empty(Comparison.Compare([], []));

    [Fact]
    public void Unrelated() =>
        Assert.Equal(
            new[] { "Removed", "Added" },
            Comparison.Compare([U("Newton")], [U("Pasta")]).Select(x => x.Kind)
        );

    [Fact]
    public void InsertionsDoNotMoveNeighbors()
    {
        var changes = Comparison.Compare([U("One"), U("Two")], [U("Zero"), U("One"), U("Two")]);
        Assert.Single(changes, c => c.Kind == "Added");
        Assert.DoesNotContain(changes, c => c.Moved);
    }

    [Fact]
    public void ReorderAndEdit()
    {
        var changes = Comparison.Compare(
            [U("Axis", "Axis moves up"), U("Base"), U("Limit")],
            [U("Base"), U("Limit"), U("Axis", "Axis moves down")]
        );
        Assert.Contains(changes, c => c.Kind == "Modified" && c.Moved);
    }

    [Fact]
    public void DuplicateSlidesRemainAmbiguous()
    {
        var c = Comparison.Compare([U("A"), U("A")], [U("A"), U("A")]);
        Assert.All(c, x => Assert.Equal("Ambiguous", x.Kind));
        Assert.Equal(2, c.Select(x => x.After).Distinct().Count());
    }

    [Fact]
    public void RepeatedHeadingUsesContent()
    {
        var c = Comparison.Compare(
            [U("A", "Dogs"), U("A", "Cats")],
            [U("A", "Cats"), U("A", "Dogs")]
        );
        Assert.Contains(c, x => x.Moved);
        Assert.DoesNotContain(c, x => x.Kind == "Ambiguous");
    }

    [Fact]
    public void FormatNeedsEvidence()
    {
        Assert.Equal(
            "Formatting",
            Comparison.Compare([U("A", "body", "x")], [U("A", "body", "y")])[0].Kind
        );
        Assert.Equal("Unchanged", Comparison.Compare([U("A")], [U("A", null, "y")])[0].Kind);
    }

    [Theory]
    [InlineData("Words")]
    [InlineData("Characters")]
    [InlineData("Sentences")]
    [InlineData("Paragraphs")]
    public void FineDiffIdentifiesBothSides(string level)
    {
        string s = Comparison.Difference("Wait 15 min.", "Wait 10 min.", level);
        Assert.Contains("[-", s);
        Assert.Contains("[+", s);
    }

    [Fact]
    public void DeterministicAcrossPermutations()
    {
        var r = new Random(42);
        for (int n = 1; n < 40; n++)
        {
            var a = Enumerable.Range(0, n).Select(i => U("Unit " + i)).ToArray();
            var b = a.OrderBy(_ => r.Next()).ToArray();
            var c = Comparison.Compare(a, b);
            Assert.All(c, x => Assert.Equal(a[x.Before!.Value], b[x.After!.Value]));
            Assert.Equal(c, Comparison.Compare(a, b));
        }
    }
}
