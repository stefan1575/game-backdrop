using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Lists every suppression under the repo root given as the only argument: one JSON array of
// { project, rule, file, line }. Generated code (obj/, bin/, *.g.cs) is skipped.
if (args.Length != 1)
{
    await Console.Error.WriteLineAsync("usage: Scan <repo root>").ConfigureAwait(false);
    return 2;
}

var root = Path.GetFullPath(args[0]);
var found = new List<Suppression>();
foreach (var file in Repo.Files(root))
{
    var project = Repo.ProjectOf(root, file);
    var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
    var name = Path.GetFileName(file);
    var text = await File.ReadAllTextAsync(file).ConfigureAwait(false);
    var hits = name switch
    {
        _ when name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) => Scanner.CSharp(text, name),
        _ when Repo.IsMSBuild(name) => Scanner.MSBuild(text, Repo.IsRootBuildFile(root, file)),
        _ when Repo.IsAnalyzerConfig(name) => Scanner.AnalyzerConfig(text),
        _ => [],
    };
    found.AddRange(hits.Select(hit => new Suppression(project, hit.Rule, relative, hit.Line)));
}

await Console.Out.WriteLineAsync(JsonSerializer.Serialize(found, Json.Options)).ConfigureAwait(false);
return 0;

internal sealed record Suppression(string Project, string Rule, string File, int Line);

internal sealed record Hit(string Rule, int Line);

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

internal static class Repo
{
    private static readonly string[] Skipped = ["bin", "obj", ".git", ".vs", "node_modules"];

    public static IEnumerable<string> Files(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (!Skipped.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                    pending.Push(child);
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (!file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
                    yield return file;
            }
        }
    }

    // The project a file belongs to: the nearest folder with a .csproj, or "(repo)" above them all.
    public static string ProjectOf(string root, string file)
    {
        for (var directory = Path.GetDirectoryName(file); directory is not null && directory.Length >= root.Length;
             directory = Path.GetDirectoryName(directory))
        {
            var project = Directory.EnumerateFiles(directory, "*.csproj").FirstOrDefault();
            if (project is not null)
                return Path.GetFileNameWithoutExtension(project);
        }

        return "(repo)";
    }

    public static bool IsMSBuild(string name) =>
        name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".rsp", StringComparison.OrdinalIgnoreCase);

    public static bool IsAnalyzerConfig(string name) =>
        name.Equals(".editorconfig", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".globalconfig", StringComparison.OrdinalIgnoreCase);

    // The repo's Directory.Build.props and .targets are where the strict configuration itself lives.
    public static bool IsRootBuildFile(string root, string file) =>
        string.Equals(Path.GetDirectoryName(file), root, StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(file).StartsWith("Directory.Build.", StringComparison.OrdinalIgnoreCase);
}

internal static partial class Scanner
{
    private static readonly string[] SuppressAttributes =
        ["SuppressMessage", "SuppressMessageAttribute", "UnconditionalSuppressMessage", "UnconditionalSuppressMessageAttribute"];

    // Properties that turn the strict configuration down when a project sets them for itself.
    private static readonly string[] Overrides =
    [
        "AnalysisLevel", "AnalysisMode", "EnforceCodeStyleInBuild", "RunAnalyzers", "RunAnalyzersDuringBuild",
        "EnableNETAnalyzers", "TreatWarningsAsErrors", "CodeAnalysisTreatWarningsAsErrors", "CodeAnalysisRuleSet",
        "ErrorLog", "Nullable", "WarningLevel", "SkipGlobalAnalyzerConfigForPackage", "StrictAllowedReferences",
        "StrictReferencesKnown", "GlobalAnalyzerConfigFiles", "EditorConfigFiles",
    ];

    public static IEnumerable<Hit> CSharp(string text, string name)
    {
        var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview));
        var rootNode = tree.GetRoot();
        if (name.Equals("GlobalSuppressions.cs", StringComparison.OrdinalIgnoreCase))
            yield return new Hit("suppression:GlobalSuppressions", 1);

        foreach (var node in rootNode.DescendantNodes(descendIntoTrivia: true))
        {
            var rule = node switch
            {
                PragmaWarningDirectiveTriviaSyntax pragma when pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword) =>
                    "suppression:#pragma warning disable",
                NullableDirectiveTriviaSyntax nullable when nullable.SettingToken.IsKind(SyntaxKind.DisableKeyword) =>
                    "suppression:#nullable disable",
                AttributeSyntax attribute when SuppressAttributes.Contains(LastName(attribute.Name), StringComparer.Ordinal) =>
                    "suppression:[SuppressMessage]",
                PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
                    "suppression:null-forgiving !",
                _ => null,
            };
            if (rule is not null)
                yield return new Hit(rule, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
        }
    }

    public static IEnumerable<Hit> MSBuild(string text, bool isRootBuildFile)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (NoWarn().IsMatch(line))
                yield return new Hit("suppression:NoWarn", i + 1);
            if (WarningsNotAsErrors().IsMatch(line))
                yield return new Hit("suppression:WarningsNotAsErrors", i + 1);
            if (!isRootBuildFile && Overrides.Any(property => IsSet(line, property)))
                yield return new Hit("suppression:override of the strict configuration", i + 1);
        }
    }

    public static IEnumerable<Hit> AnalyzerConfig(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('#') || line.StartsWith(';'))
                continue;
            var severity = Severity().Match(line);
            if (severity.Success)
                yield return new Hit("suppression:severity " + severity.Groups["level"].Value.ToUpperInvariant(), i + 1);
            if (GeneratedCode().IsMatch(line))
                yield return new Hit("suppression:generated_code", i + 1);
        }
    }

    private static string LastName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => name.ToString(),
    };

    // <Property>, or Property="..." as item metadata in attribute form.
    private static bool IsSet(string line, string property) =>
        line.Contains('<' + property, StringComparison.OrdinalIgnoreCase)
        || line.Contains(' ' + property + '=', StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"<NoWarn\b|\bNoWarn\s*=|[-/]nowarn\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoWarn();

    [GeneratedRegex(@"<WarningsNotAsErrors\b|\bWarningsNotAsErrors\s*=|[-/]warnaserror-", RegexOptions.IgnoreCase)]
    private static partial Regex WarningsNotAsErrors();

    // A rule or category set to none, silent, suggestion or default, either as
    // `dotnet_diagnostic.X.severity = none` or as an option's `= value:none` suffix.
    [GeneratedRegex(@"(\.severity\s*=\s*|=[^#;]*:\s*)(?<level>none|silent|suggestion|default)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Severity();

    [GeneratedRegex(@"^generated_code\s*=\s*true\b", RegexOptions.IgnoreCase)]
    private static partial Regex GeneratedCode();
}
