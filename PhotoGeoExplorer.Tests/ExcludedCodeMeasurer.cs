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
internal readonly record struct CodeSize(int Lines, int Branches);

/// <summary>
/// カバレッジの計測対象から外したコードの大きさを、ソースの構文から数える（#517）
/// </summary>
internal sealed class ExcludedCodeMeasurer
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    // 値は、#if のシンボルの組み合わせごとの構文。
    // ビルドの構成（パッケージ版・非パッケージ版など）によって有効になる側が変わるため、どちらの側も数える
    private readonly Dictionary<string, List<CompilationUnitSyntax>> _sources;

    /// <param name="sources">キーはリポジトリのルートからの「/」区切りのパス、値はソースの内容</param>
    public ExcludedCodeMeasurer(IEnumerable<KeyValuePair<string, string>> sources)
    {
        _sources = sources.ToDictionary(source => source.Key, source => ParseVariants(source.Key, source.Value), StringComparer.Ordinal);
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
            .ToDictionary(source => source.Key, source => Measure(source.Value.SelectMany(root => root.Members)), StringComparer.Ordinal);
    }

    /// <summary>
    /// [ExcludeFromCodeCoverage] を付けた型またはメンバーを数える。型の除外は、属性のない partial の宣言にも及ぶ
    /// </summary>
    /// <param name="target">型の完全名、または「型の完全名.メンバー名」</param>
    public CodeSize MeasureMember(string target)
    {
        var types = _sources.Values
            .SelectMany(variants => variants)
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
            ? Measure(declarations)
            : throw new InvalidOperationException($"除外の対象がソースに見つかりません: {target}");
    }

    private static List<CompilationUnitSyntax> ParseVariants(string path, string text)
    {
        var symbols = CSharpSyntaxTree.ParseText(text, ParseOptions, path)
            .GetRoot()
            .DescendantNodes(descendIntoTrivia: true)
            .OfType<ConditionalDirectiveTriviaSyntax>()
            .SelectMany(directive => directive.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            .Select(name => name.Identifier.ValueText)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return Enumerable.Range(0, 1 << symbols.Count)
            .Select(bits => symbols.Where((_, index) => (bits & (1 << index)) != 0))
            .Select(defined => Parse(path, text, ParseOptions.WithPreprocessorSymbols(defined)))
            .ToList();
    }

    private static CompilationUnitSyntax Parse(string path, string text, CSharpParseOptions options)
    {
        var tree = CSharpSyntaxTree.ParseText(text, options, path);
        var error = tree.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return error is null
            ? tree.GetCompilationUnitRoot()
            : throw new InvalidDataException($"ソースを解析できません: {error}");
    }

    // 同じソースを複数の組み合わせで解析しているため、位置で重複を除く
    private static CodeSize Measure(IEnumerable<SyntaxNode> nodes)
    {
        var lines = new HashSet<(string Path, int Line)>();
        var branches = new HashSet<(string Path, int Position)>();
        foreach (var node in nodes)
        {
            var path = node.SyntaxTree.FilePath;
            foreach (var token in node.DescendantTokens().Where(token => token.Span.Length > 0))
            {
                var span = token.GetLocation().GetLineSpan();
                for (var line = span.StartLinePosition.Line; line <= span.EndLinePosition.Line; line++)
                {
                    lines.Add((path, line));
                }
            }

            foreach (var token in node.DescendantNodes().Select(GetBranchToken).OfType<SyntaxToken>())
            {
                branches.Add((path, token.SpanStart));
            }
        }

        return new CodeSize(lines.Count, branches.Count);
    }

    // 分岐を表す字句。構文全体の範囲は #if の組み合わせで変わり得るため、位置の比較にはこれを使う
    private static SyntaxToken? GetBranchToken(SyntaxNode node) => node switch
    {
        IfStatementSyntax statement => statement.IfKeyword,
        ForStatementSyntax statement => statement.ForKeyword,
        CommonForEachStatementSyntax statement => statement.ForEachKeyword,
        WhileStatementSyntax statement => statement.WhileKeyword,
        DoStatementSyntax statement => statement.DoKeyword,
        CaseSwitchLabelSyntax label => label.Keyword,
        CasePatternSwitchLabelSyntax label => label.Keyword,
        SwitchExpressionArmSyntax arm => arm.EqualsGreaterThanToken,
        CatchClauseSyntax clause => clause.CatchKeyword,
        ConditionalExpressionSyntax expression => expression.QuestionToken,
        BinaryExpressionSyntax expression when expression.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression
            => expression.OperatorToken,
        _ => null
    };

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
