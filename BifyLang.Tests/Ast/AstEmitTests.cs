using System.Text.Json;
using BifyLang.Ast;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using BifyLang.Parser;

namespace BifyLang.Tests.AstEmission;

[TestFixture]
public class AstEmitTests
{
    private static AstModule Parse(string code)
    {
        var bag = new DiagnosticBag();
        var lexer = new MyLexer(code, bag, "test.bify");
        var tokens = lexer.Tokenize();
        var parser = new AstTree(code.Split('\n'), bag, "test.bify");
        return (AstModule)parser.ParseTokens(tokens);
    }

    [Test]
    public void ToJson_ValidModule_ProducesValidJsonWithNodesAndPositions()
    {
        const string code = """
            public func add(a: int, b: int) -> int {
                return a + b;
            }
            """;

        AstModule module = Parse(code);
        string json = module.ToJson();

        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        Assert.That(root.GetProperty("type").GetString(), Is.EqualTo("AstModule"));
        Assert.That(root.GetProperty("isPoison").GetBoolean(), Is.False);

        JsonElement children = root.GetProperty("children");
        Assert.That(children.GetArrayLength(), Is.GreaterThanOrEqualTo(1));

        JsonElement funcNode = children[0];
        Assert.That(funcNode.GetProperty("type").GetString(), Is.EqualTo("AstFunctionDecl"));
        Assert.That(funcNode.GetProperty("line").GetInt32(), Is.EqualTo(1));
        Assert.That(funcNode.GetProperty("children").GetArrayLength(), Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void ToJson_PoisonNode_MarksIsPoisonTrue()
    {
        const string code = "public func ( { }";

        AstModule module = Parse(code);
        string json = module.ToJson();

        using var doc = JsonDocument.Parse(json);
        Assert.That(json, Does.Contain("\"isPoison\": true"));
    }

    [Test]
    public void TokensToJson_ValidCode_ProducesStructuredTokenArray()
    {
        const string code = "val x: int = 42;";
        var bag = new DiagnosticBag();
        var tokens = new MyLexer(code, bag, "test.bify").Tokenize();

        string json = tokens.TokensToJson();
        using var doc = JsonDocument.Parse(json);
        JsonElement arr = doc.RootElement;

        Assert.That(arr.ValueKind, Is.EqualTo(JsonValueKind.Array));
        Assert.That(arr.GetArrayLength(), Is.GreaterThanOrEqualTo(6));

        JsonElement first = arr[0];
        Assert.That(first.GetProperty("index").GetInt32(), Is.EqualTo(0));
        Assert.That(first.GetProperty("type").GetString(), Is.EqualTo("VAL"));
        Assert.That(first.GetProperty("value").GetString(), Is.EqualTo("val"));
        Assert.That(first.GetProperty("line").GetInt32(), Is.EqualTo(1));
        Assert.That(first.GetProperty("col").GetInt32(), Is.EqualTo(1));
        Assert.That(first.GetProperty("length").GetInt32(), Is.EqualTo(3));
        Assert.That(first.GetProperty("isPoison").GetBoolean(), Is.False);
    }

    [Test]
    public void TokensToJson_InvalidCharacter_MarksPoisonTrue()
    {
        const string code = "val @ = 1;";
        var bag = new DiagnosticBag();
        var tokens = new MyLexer(code, bag, "test.bify").Tokenize();

        string json = tokens.TokensToJson();
        using var doc = JsonDocument.Parse(json);
        Assert.That(json, Does.Contain("\"isPoison\": true"));
    }

    [Test]
    public void ToJson_FunctionWithParams_SerializesAstParamNodes()
    {
        const string code = """
            public func add(a: int, mut b: float) -> int {
                return a;
            }
            """;

        AstModule module = Parse(code);
        string json = module.ToJson();

        using var doc = JsonDocument.Parse(json);
        Assert.That(json, Does.Contain("\"type\": \"AstFunctionDecl\""));
        Assert.That(json, Does.Contain("\"type\": \"AstParam\""));
        Assert.That(json, Does.Contain("\"token\": \"a\""));
        Assert.That(json, Does.Contain("\"token\": \"b\""));
        Assert.That(json, Does.Contain("\"token\": \"mut\""));
    }
}
