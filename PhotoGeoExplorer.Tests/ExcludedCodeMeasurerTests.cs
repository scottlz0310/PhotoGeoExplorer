using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class ExcludedCodeMeasurerTests
{
    [Theory]
    [InlineData("int M() => 1;", 1, 0)]
    [InlineData("// コメント\n\n/* 複数行の\nコメント */\nint M() => 1; // 行末", 1, 0)]
    [InlineData("string M() => \"if (a && b) // 文字列\";", 1, 0)]
    [InlineData("string M() => \"\"\"\n  a\n\n  b\n  \"\"\";", 5, 0)]
    [InlineData("void M(bool a, bool b) { if (a && b) { } else if (a || b) { } }", 1, 4)]
    [InlineData("bool M(bool a, bool b, bool c) => a && b && c;", 1, 2)]
    [InlineData("void M(bool a, bool b) { if (a) if (b) { } }", 1, 2)]
    [InlineData("void M(int[] x) { foreach (var i in x) { } for (;;) { } }", 1, 2)]
    [InlineData("void M() { while (true) { } }", 1, 1)]
    [InlineData("void M() { do { } while (true); }", 1, 1)]
    [InlineData("void M() { try { } catch (System.Exception) { } finally { } }", 1, 1)]
    [InlineData("int M(int x) { switch (x) { case 1: case 2: return 1; case > 5: return 2; default: return 0; } }", 1, 3)]
    [InlineData("int M(int x) => x switch { 1 => 2, _ => x > 0 ? 1 : 0 };", 1, 3)]
    public void CountsCodeLinesAndBranches(string member, int expectedLines, int expectedBranches)
    {
        var measurer = Create(("A.cs", $"using System;\n\nnamespace N;\n\nclass C\n{{\n{member}\n}}\n"));

        // 型の宣言と波かっこの 3 行を除く
        var size = measurer.MeasureMember("N.C");

        Assert.Equal(new CodeSize(expectedLines + 3, expectedBranches), size);
    }

    [Fact]
    public void TypeExclusionCoversEveryPartialDeclaration()
    {
        var measurer = Create(
            ("A.cs", "namespace N;\n[ExcludeFromCodeCoverage]\npartial class C { }"),
            ("B.cs", "namespace N;\npartial class C { void M() { if (true) { } } }"),
            ("C.cs", "namespace Other;\nclass C { void M() { if (true) { } } }"));

        Assert.Equal(new CodeSize(3, 1), measurer.MeasureMember("N.C"));
    }

    [Theory]
    [InlineData("", "", 1, 1)]
    [InlineData("if (b) { }", "", 2, 2)]
    [InlineData("", "if (b) { }", 2, 2)]
    [InlineData("if (b) { }", "if (c) { }", 3, 3)]
    [InlineData("#if Y\nif (b) { }\n#else\nif (c) { }\n#endif", "#if Z\nif (d) { }\n#endif", 4, 4)]
    public void CountsBothSidesOfConditionalCompilationOnce(string whenDefined, string otherwise, int expectedLines, int expectedBranches)
    {
        var body = $"if (a) {{ }}\n#if !X\n{otherwise}\n#else\n{whenDefined}\n#endif";
        var measurer = Create(("A.cs", $"class C\n{{\nvoid M(bool a, bool b, bool c, bool d)\n{{\n{body}\n}}\n}}"));

        // 型とメソッドの宣言、波かっこの 6 行を除く
        Assert.Equal(new CodeSize(expectedLines + 6, expectedBranches), measurer.MeasureMember("C"));
    }

    [Fact]
    public void MemberDeclaredOnlyUnderASymbolIsMeasured()
    {
        var measurer = Create(("A.cs", "class C\n{\n#if X\n[ExcludeFromCodeCoverage]\nvoid M() { if (true) { } }\n#endif\n}"));

        Assert.Equal(new CodeSize(2, 1), measurer.MeasureMember("C.M"));
    }

    [Fact]
    public void MemberExclusionCountsOnlyTheExcludedMember()
    {
        var measurer = Create(("A.cs", """
            namespace N;
            class C
            {
                [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage(Justification = "理由")]
                void M() { if (true) { } }
                void M(int x) { if (true) { } }
                void Other() { if (true) { } }
            }
            """));

        Assert.Equal(new CodeSize(2, 1), measurer.MeasureMember("N.C.M"));
    }

    [Fact]
    public void NestedTypeUsesTheReflectionName()
    {
        var measurer = Create(("A.cs", "namespace N;\nclass C\n{\nclass D { }\n}"));

        Assert.Equal(new CodeSize(1, 0), measurer.MeasureMember("N.C+D"));
    }

    [Theory]
    [InlineData("App/Panes/**/*.xaml.cs", "App/Panes/A.xaml.cs|App/Panes/X/Y/B.xaml.cs")]
    [InlineData("App/Panes/X/C.cs", "App/Panes/X/C.cs")]
    [InlineData("App/**", "App/Panes/A.xaml.cs|App/Panes/X/C.cs|App/Panes/X/Y/B.xaml.cs")]
    [InlineData("Other/**", "")]
    public void MeasureFilesExpandsIgnorePatterns(string pattern, string expected)
    {
        var measurer = Create(
            ("App/Panes/A.xaml.cs", "class A { }"),
            ("App/Panes/X/Y/B.xaml.cs", "class B { }"),
            ("App/Panes/X/C.cs", "class C { }"));

        Assert.Equal(expected, string.Join('|', measurer.MeasureFiles(pattern).Keys.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void UnknownTargetFails()
        => Assert.Throws<InvalidOperationException>(() => Create(("A.cs", "class C { void M() { } }")).MeasureMember("C.M"));

    [Fact]
    public void SourceThatCannotBeParsedFails()
        => Assert.Throws<InvalidDataException>(() => Create(("A.cs", "class C {")));

    private static ExcludedCodeMeasurer Create(params (string Path, string Text)[] sources)
        => new(sources.Select(source => KeyValuePair.Create(source.Path, source.Text)));
}
