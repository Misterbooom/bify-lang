#nullable enable
using System.Text.Json;
using System.Text.RegularExpressions;
using BifyLang.Lexer;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Syntax;

[TestFixture]
public class TextMateGrammarTests : BifyTestBase
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BifyLang.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        Assert.Fail("Could not locate repository root containing BifyLang.sln.");
        return string.Empty;
    }

    private static string BundleDir => Path.Combine(FindRepoRoot(), "tools", "syntax", "bify.tmbundle");
    private static string GrammarPath => Path.Combine(BundleDir, "Syntaxes", "bify.tmLanguage.json");
    private static string PackageJsonPath => Path.Combine(BundleDir, "package.json");
    private static string LanguageConfigPath => Path.Combine(BundleDir, "language-configuration.json");
    private static string InfoPlistPath => Path.Combine(BundleDir, "info.plist");
    private static string ShowcasePath => Path.Combine(BundleDir, "Examples", "showcase.bify");

    [Test]
    public void BundleManifestFiles_ExistAndAreValid()
    {
        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(InfoPlistPath), Is.True, "info.plist is missing");
            Assert.That(File.Exists(PackageJsonPath), Is.True, "package.json is missing");
            Assert.That(File.Exists(LanguageConfigPath), Is.True, "language-configuration.json is missing");
            Assert.That(File.Exists(GrammarPath), Is.True, "Syntaxes/bify.tmLanguage.json is missing");
            Assert.That(File.Exists(ShowcasePath), Is.True, "Examples/showcase.bify is missing");
        });

        using var pkg = JsonDocument.Parse(File.ReadAllText(PackageJsonPath));
        var contributes = pkg.RootElement.GetProperty("contributes");
        var languages = contributes.GetProperty("languages");
        Assert.That(languages.GetArrayLength(), Is.EqualTo(1));
        var lang = languages[0];
        Assert.That(lang.GetProperty("id").GetString(), Is.EqualTo("bify"));
        var extensions = lang.GetProperty("extensions").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.That(extensions, Does.Contain(".bify"));

        var grammars = contributes.GetProperty("grammars");
        Assert.That(grammars.GetArrayLength(), Is.EqualTo(1));
        var grammarEntry = grammars[0];
        Assert.That(grammarEntry.GetProperty("scopeName").GetString(), Is.EqualTo("source.bify"));
        Assert.That(grammarEntry.GetProperty("path").GetString(), Is.EqualTo("./Syntaxes/bify.tmLanguage.json"));

        using var langCfg = JsonDocument.Parse(File.ReadAllText(LanguageConfigPath));
        Assert.That(langCfg.RootElement.GetProperty("comments").GetProperty("lineComment").GetString(), Is.EqualTo("//"));

        using var grammar = JsonDocument.Parse(File.ReadAllText(GrammarPath));
        Assert.That(grammar.RootElement.GetProperty("scopeName").GetString(), Is.EqualTo("source.bify"));
        Assert.That(grammar.RootElement.TryGetProperty("patterns", out _), Is.True);
        Assert.That(grammar.RootElement.TryGetProperty("repository", out _), Is.True);
    }

    [Test]
    public void GrammarRegexPatterns_AreAllValid()
    {
        using var grammar = JsonDocument.Parse(File.ReadAllText(GrammarPath));
        var patterns = new List<(string Path, string Pattern)>();
        CollectRegexPatterns(grammar.RootElement, "$", patterns);

        Assert.That(patterns.Count, Is.GreaterThan(0), "Grammar should define regex patterns.");

        Assert.Multiple(() =>
        {
            foreach (var (path, pattern) in patterns)
            {
                Assert.DoesNotThrow(
                    () => _ = new Regex(pattern, RegexOptions.CultureInvariant),
                    $"Invalid regex at {path}: {pattern}");
            }
        });
    }

    [Test]
    public void GrammarKeywords_CoverAllLexerWordTokens()
    {
        var grammarRegexes = LoadAllMatchRegexes();
        var lexerWordTokens = TokenConfig.MultiCharTokens.Keys
            .Where(k => k.All(char.IsLetter))
            .ToList();

        Assert.That(lexerWordTokens, Is.Not.Empty);

        Assert.Multiple(() =>
        {
            foreach (string keyword in lexerWordTokens)
            {
                bool matched = grammarRegexes.Any(r => r.IsMatch(keyword));
                Assert.That(matched, Is.True, $"Lexer keyword '{keyword}' is not matched by bify.tmLanguage.json.");
            }
        });
    }

    [Test]
    public void GrammarModifiersAndBuiltInTypes_AreCovered()
    {
        using var grammar = JsonDocument.Parse(File.ReadAllText(GrammarPath));
        var repo = grammar.RootElement.GetProperty("repository");

        var modifierRegex = new Regex(
            repo.GetProperty("keywords").GetProperty("patterns")[3].GetProperty("match").GetString()!,
            RegexOptions.CultureInvariant);

        string[] expectedModifiers =
        [
            "public", "private", "protected", "static", "virtual", "override",
            "abstract", "final", "weak", "ref", "unsafe", "extern"
        ];

        var primitiveRegex = new Regex(
            repo.GetProperty("types").GetProperty("patterns")[0].GetProperty("match").GetString()!,
            RegexOptions.CultureInvariant);

        string[] expectedPrimitives =
        [
            "i8", "i16", "i32", "i64", "u8", "u16", "u32", "u64",
            "float", "double", "bool", "void", "string", "ptr"
        ];

        Assert.Multiple(() =>
        {
            foreach (string mod in expectedModifiers)
                Assert.That(modifierRegex.IsMatch(mod), Is.True, $"Modifier '{mod}' missing from storage.modifier.bify.");

            foreach (string primitive in expectedPrimitives)
                Assert.That(primitiveRegex.IsMatch(primitive), Is.True, $"Primitive type '{primitive}' missing from storage.type.primitive.bify.");
        });
    }

    [Test]
    public void ShowcaseFile_CompilesCleanly()
    {
        string code = File.ReadAllText(ShowcasePath);
        using var module = Bify.Compile(code);
        module.AssertValid();
    }

    private static List<Regex> LoadAllMatchRegexes()
    {
        using var grammar = JsonDocument.Parse(File.ReadAllText(GrammarPath));
        var patterns = new List<(string Path, string Pattern)>();
        CollectRegexPatterns(grammar.RootElement, "$", patterns);
        return patterns.Select(p => new Regex(p.Pattern, RegexOptions.CultureInvariant)).ToList();
    }

    private static void CollectRegexPatterns(JsonElement element, string path, List<(string Path, string Pattern)> output)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    string childPath = $"{path}.{prop.Name}";
                    if (prop.Name is "match" or "begin" or "end" && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        output.Add((childPath, prop.Value.GetString()!));
                    }
                    else
                    {
                        CollectRegexPatterns(prop.Value, childPath, output);
                    }
                }
                break;

            case JsonValueKind.Array:
                int index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    CollectRegexPatterns(item, $"{path}[{index}]", output);
                    index++;
                }
                break;
        }
    }
}
