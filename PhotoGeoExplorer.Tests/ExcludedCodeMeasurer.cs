using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 除外したコードの大きさ
/// </summary>
/// <param name="Lines">コードのある行数。空行・コメントだけの行・using は数えない</param>
/// <param name="Branches">分岐の数。if・繰り返し・case・switch 式の腕・catch・?:・&amp;&amp;・|| を数える</param>
internal readonly record struct CodeSize(int Lines, int Branches)
{
    public static CodeSize operator +(CodeSize left, CodeSize right)
        => new(left.Lines + right.Lines, left.Branches + right.Branches);
}

/// <summary>
/// カバレッジの計測対象から外したコードの大きさを、ソースの構文から数える（#517）
/// </summary>
internal sealed class ExcludedCodeMeasurer
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private readonly Dictionary<string, CompilationUnitSyntax> _sources;

    /// <param name="sources">キーはリポジトリのルートからの「/」区切りのパス、値はソースの内容</param>
    public ExcludedCodeMeasurer(IEnumerable<KeyValuePair<string, string>> sources)
    {
        _sources = sources.ToDictionary(source => source.Key, source => Parse(source.Key, source.Value), StringComparer.Ordinal);
    }

    public static ExcludedCodeMeasurer FromRepository(string root, params string[] projects)
    {
        var files = projects
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Select(path => KeyValuePair.Create(Path.GetRelativePath(root, path).Replace('\\', '/'), path))
            .Where(file => !file.Key.Split('/').Any(segment => segment is "obj" or "bin"));

        return new ExcludedCodeMeasurer(files.Select(file => KeyValuePair.Create(file.Key, File.ReadAllText(file.Value))));
    }

    /// <summary>
    /// codecov.yml の ignore に一致するファイルを、ファイルごとに数える
    /// </summary>
    public Dictionary<string, CodeSize> MeasureFiles(string ignorePattern)
    {
        var pattern = ToRegex(ignorePattern);
        return _sources
            .Where(source => pattern.IsMatch(source.Key))
            .ToDictionary(source => source.Key, source => Sum(source.Value.Members), StringComparer.Ordinal);
    }

    /// <summary>
    /// [ExcludeFromCodeCoverage] を付けた型またはメンバーを数える。型の除外は、属性のない partial の宣言にも及ぶ
    /// </summary>
    /// <param name="target">型の完全名、または「型の完全名.メンバー名」</param>
    public CodeSize MeasureMember(string target)
    {
        var types = _sources.Values
            .SelectMany(root => root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            .Select(type => (Name: GetFullName(type), Syntax: type))
            .ToList();
        var declarations = types.Where(type => type.Name == target).Select(type => type.Syntax).ToList<MemberDeclarationSyntax>();
        if (declarations.Count == 0)
        {
            declarations = types
                .SelectMany(type => type.Syntax.Members
                    .Where(member => IsExcluded(member) && $"{type.Name}.{GetMemberName(member)}" == target))
                .ToList();
        }

        return declarations.Count > 0
            ? Sum(declarations)
            : throw new InvalidOperationException($"除外の対象がソースに見つかりません: {target}");
    }

    private static CompilationUnitSyntax Parse(string path, string text)
    {
        var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path);
        var error = tree.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return error is null
            ? tree.GetCompilationUnitRoot()
            : throw new InvalidDataException($"ソースを解析できません: {error}");
    }

    private static CodeSize Sum(IEnumerable<SyntaxNode> nodes)
        => nodes.Aggregate(default(CodeSize), (total, node) => total + Measure(node));

    private static CodeSize Measure(SyntaxNode node)
    {
        var lines = new HashSet<int>();
        foreach (var token in node.DescendantTokens().Where(token => token.Span.Length > 0))
        {
            var span = token.GetLocation().GetLineSpan();
            lines.UnionWith(Enumerable.Range(span.StartLinePosition.Line, span.EndLinePosition.Line - span.StartLinePosition.Line + 1));
        }

        return new CodeSize(lines.Count, node.DescendantNodes().Count(IsBranch));
    }

    private static bool IsBranch(SyntaxNode node) => node.Kind() is
        SyntaxKind.IfStatement
        or SyntaxKind.ForStatement
        or SyntaxKind.ForEachStatement
        or SyntaxKind.ForEachVariableStatement
        or SyntaxKind.WhileStatement
        or SyntaxKind.DoStatement
        or SyntaxKind.CaseSwitchLabel
        or SyntaxKind.CasePatternSwitchLabel
        or SyntaxKind.SwitchExpressionArm
        or SyntaxKind.CatchClause
        or SyntaxKind.ConditionalExpression
        or SyntaxKind.LogicalAndExpression
        or SyntaxKind.LogicalOrExpression;

    private static bool IsExcluded(MemberDeclarationSyntax member)
        => member.AttributeLists
            .SelectMany(list => list.Attributes)
            .Any(attribute => attribute.Name.ToString().Split('.')[^1] is "ExcludeFromCodeCoverage" or "ExcludeFromCodeCoverageAttribute");

    private static string? GetMemberName(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        ConstructorDeclarationSyntax constructor => constructor.Modifiers.Any(SyntaxKind.StaticKeyword) ? ".cctor" : ".ctor",
        _ => null
    };

    // リフレクションの Type.FullName に合わせ、入れ子の型は「+」でつなぐ
    private static string GetFullName(TypeDeclarationSyntax type)
    {
        var typeName = string.Join('+', type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Reverse().Select(item => item.Identifier.ValueText));
        var namespaceName = string.Join('.', type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(item => item.Name.ToString()));
        return namespaceName.Length == 0 ? typeName : $"{namespaceName}.{typeName}";
    }

    private static Regex ToRegex(string ignorePattern)
    {
        var body = Regex.Escape(ignorePattern)
            .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal);
        return new Regex($"^{body}$", RegexOptions.CultureInvariant);
    }
}
