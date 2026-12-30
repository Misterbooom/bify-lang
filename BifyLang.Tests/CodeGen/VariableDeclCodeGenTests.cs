#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class VariableDeclCodeGenTests : BifyTestBase
{
    [TestCase("val uninit;", TestName = "VarDecl_Error_VarUninitialized")]
    [TestCase("val i: i32 = 3.14;", TestName = "VarDecl_Error_ImplicitFloatToInt")]
    [TestCase("val x: i32 = \"cannot convert string to int\";", TestName = "VarDecl_Error_IncompatibleTypes")]
    public void VarDecl_TypeErrors(string decl)
    {
        AssertCompileError($"func test() {{ {decl} }}", DiagnosticKind.TYPE);
    }

    [Test]
    public void VarDecl_NullFlagNode_DoesNotThrow()
    {
        using var tc = new ExpressionTestContext();
        tc.Ctx.FunctionEntry = tc.Function.FirstBasicBlock;
        var varId = new Ast.AstIdentifier(new global::BifyLang.Lexer.Token(global::BifyLang.Lexer.TokenType.IDENTIFIER, "x"), "x");
        var val = new Ast.AstInteger(new global::BifyLang.Lexer.Token(global::BifyLang.Lexer.TokenType.NUMBER, "7"), 7);
        var assign = new Ast.AstAssignment(new global::BifyLang.Lexer.Token(global::BifyLang.Lexer.TokenType.EQ, "="), varId, val);
        var typeId = new Ast.AstIdentifier(new global::BifyLang.Lexer.Token(global::BifyLang.Lexer.TokenType.IDENTIFIER, "i32"), "i32");
        var decl = new Ast.AstVarDecl(varId.Token, assign, typeId, flagNode: null);

        Assert.DoesNotThrow(() => new BifyLang.CodeGen.Statements.VariableDeclGen(tc.Ctx).EmitVariableDecl(decl));
    }

    [Test]
    public void VarDecl_PoisonRecovery_SuppressesCascadingUndefinedVariableAndContinues()
    {
        string code = """
        func test() {
            val a: i32 = ;
            val b: i32 = a + 1;
            val c: i32 = "bad";
        }
        """;
        var diagnostics = new DiagnosticBag();
        Bify.Compile(code, diagnostics);

        Assert.That(diagnostics.HasErrors, Is.True);
        Assert.That(diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.SYNTAX && d.Location.LineNumber == 2), Is.True);
        Assert.That(diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.TYPE && d.Location.LineNumber == 4), Is.True);
        Assert.That(diagnostics.Diagnostics.Any(d => d.Message.Contains("is not defined")), Is.False);
    }
}
