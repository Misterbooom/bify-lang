#nullable enable
using BifyLang.Ast;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Syntax;

[TestFixture]
public class AstVerificationTests : BifyTestBase
{
    [Test]
    public void AstVerificationTest()
    {
        string testCode = @"
class Entity {
    public mut id: int = 1;
    mut data: UnknownType;
    public constructor(id: int, ptr: UnknownType*) {
        this.id = id;
    }
    public func getData() -> UnknownType* {
        return data;
    }
}

func calculate(x: int, ptr: CustomClass*, list: int[]) -> int {
    mut localVal: int = 42;
    val obj: CustomClass;
    val p: CustomClass* = ptr;
    val dblPtr: int**;
    mut buffer: int[10];
    val classPtrs: CustomClass*[5];
    val limit: int = 100;
    val product = x * localVal;

    for (mut it: CustomClass* = p; it != null; it++) {
        localVal = localVal + 1;
    }

    localVal = x * limit;
    buffer[0] = localVal;
    return localVal;
}

func main() {
    val ent: Entity = new Entity(1, null);
}
";

        var module = Bify.Parse(testCode);

        Assert.That(module.ChildNodes.Count, Is.EqualTo(3));
        Assert.That(module.ChildNodes[0], Is.InstanceOf<AstClass>());

        var cls = (AstClass)module.ChildNodes[0];
        Assert.That(cls.BodyNode, Is.InstanceOf<AstBlock>());
        var clsBody = (AstBlock)cls.BodyNode;
        Assert.That(clsBody.ChildNodes.Count, Is.EqualTo(4));

        Assert.That(module.ChildNodes[1], Is.InstanceOf<AstFunctionDecl>());
        var fn = (AstFunctionDecl)module.ChildNodes[1];
        Assert.That(fn.BlockNode.ChildNodes.Count, Is.EqualTo(12));

        Assert.That(module.ChildNodes[2], Is.InstanceOf<AstFunctionDecl>());
    }

    [Test]
    public void ImportStatementTest()
    {
        string testCode = @"import ""/path/to/file""";
        var module = Bify.Parse(testCode);

        Assert.That(module.ChildNodes.Count, Is.EqualTo(1));
        Assert.That(module.ChildNodes[0], Is.InstanceOf<AstImport>());
        var importNode = (AstImport)module.ChildNodes[0];
        Assert.That(importNode.Path, Is.EqualTo("/path/to/file"));
    }

    [Test]
    public void ImportStatementWithSemicolonTest()
    {
        string testCode = @"
import ""/path/to/file"";
import ""./another/file.bify"";
";
        var module = Bify.Parse(testCode);

        Assert.That(module.ChildNodes.Count, Is.EqualTo(2));
        Assert.That(module.ChildNodes[0], Is.InstanceOf<AstImport>());
        Assert.That(((AstImport)module.ChildNodes[0]).Path, Is.EqualTo("/path/to/file"));
        Assert.That(module.ChildNodes[1], Is.InstanceOf<AstImport>());
        Assert.That(((AstImport)module.ChildNodes[1]).Path, Is.EqualTo("./another/file.bify"));
    }

    [Test]
    public void AstModuleNameFromPathTest()
    {
        var module1 = new AstModule("path/second/test.bify", []);
        Assert.That(module1.Name, Is.EqualTo("test"));

        var module2 = new AstModule("", "path/second/my_module.bify", []);
        Assert.That(module2.Name, Is.EqualTo("my_module"));

        var module3 = new AstModule("custom_name", "", []);
        Assert.That(module3.Name, Is.EqualTo("custom_name"));
    }

    [Test]
    public void AstModuleInvalidIdentifierTest()
    {
        BifyAssert.ActionThrows(DiagnosticKind.NAME, () => new AstModule("path/second/test-module.bify", []));
        BifyAssert.ActionThrows(DiagnosticKind.NAME, () => new AstModule("path/second/test*module.bify", []));
        BifyAssert.ActionThrows(DiagnosticKind.NAME, () => new AstModule("path/second/123test.bify", []));
        BifyAssert.ActionThrows(DiagnosticKind.NAME, () => new AstModule("path/second/test module.bify", []));

        var validModule = new AstModule("valid_mod", []);
        BifyAssert.ActionThrows(DiagnosticKind.NAME, () => validModule.Name = "invalid-name");
    }

    [Test]
    public void AstModuleSourceCodeRememberedTest()
    {
        string testCode = "val a: int = 10;\nval b: int = 20;";
        var module = Bify.Parse(testCode);

        Assert.That(module.SourceCode, Is.Not.Null);
        Assert.That(module.SourceCode.Length, Is.EqualTo(2));
        Assert.That(module.SourceCode[0], Is.EqualTo("val a: int = 10;"));
        Assert.That(module.SourceCode[1], Is.EqualTo("val b: int = 20;"));
        Assert.That(module.SourceLines, Is.EqualTo(module.SourceCode));
    }

    [Test]
    public void DottedTypeDeclarationAndNewTest()
    {
        string testCode = "val pr: testModule.Printer = new testModule.Printer();";
        var module = Bify.Parse(testCode);

        Assert.That(module.ChildNodes.Count, Is.EqualTo(1));
        Assert.That(module.ChildNodes[0], Is.InstanceOf<AstVarDecl>());
        var varDecl = (AstVarDecl)module.ChildNodes[0];
        Assert.That(varDecl.Type, Is.InstanceOf<AstMemberAccess>());
        var typeAccess = (AstMemberAccess)varDecl.Type;
        Assert.That(typeAccess.Left.Token.Value, Is.EqualTo("testModule"));
        Assert.That(typeAccess.Right.Token.Value, Is.EqualTo("Printer"));
        Assert.That(varDecl.AssignmentNode.Right, Is.InstanceOf<AstNew>());
        var astNew = (AstNew)varDecl.AssignmentNode.Right;
        Assert.That(astNew.ValueNode, Is.InstanceOf<AstMemberAccess>());
    }

    [Test]
    public void CatchExpression_BlockCallValueChainingAndPrecedence_ProducesAstCatch()
    {
        string code = """
        func main() {
            getError() catch err -> {
                println(err);
            }
            val a = getError() catch err -> 0;
            val b = this.getError() catch err -> handle(err);
            val c = getError() catch err -> {
                println(err);
                42;
            };
            val d = 10 + getError() catch err -> 5;
            val e = getA() catch e1 -> getB() catch e2 -> -1;
            println(getError() catch err -> { 1; }, 2);
        }
        """;

        var bag = new DiagnosticBag();
        var module = Bify.Parse(code, bag);
        Assert.That(bag.HasErrors, Is.False,
            string.Join("; ", bag.Diagnostics.Select(d => $"{d.Kind}: {d.Message}")));

        var fn = (AstFunctionDecl)module.ChildNodes[0];
        var stmts = fn.BlockNode.ChildNodes.Select(n => n is AstLine l ? l.Child : n).ToList();
        Assert.That(stmts.Count, Is.EqualTo(7));

        // 1. Standalone statement with block: getError() catch err -> { println(err); }
        var stmtCatch = stmts[0] as AstCatch;
        Assert.That(stmtCatch, Is.Not.Null);
        Assert.That(stmtCatch!.OperandNode, Is.InstanceOf<AstCall>());
        Assert.That(stmtCatch.ErrorVarNode.Name, Is.EqualTo("err"));
        Assert.That(stmtCatch.HandlerNode, Is.InstanceOf<AstBlock>());
        Assert.That(((AstBlock)stmtCatch.HandlerNode).ChildNodes.Count, Is.EqualTo(1));

        // 2. Value fallback: val a = getError() catch err -> 0;
        var catchVal = (AstCatch)((AstVarDecl)stmts[1]).AssignmentNode.Right;
        Assert.That(catchVal.ErrorVarNode.Name, Is.EqualTo("err"));
        Assert.That(catchVal.HandlerNode, Is.InstanceOf<AstInteger>());

        // 3. Function call fallback on member call: val b = this.getError() catch err -> handle(err);
        var catchCall = (AstCatch)((AstVarDecl)stmts[2]).AssignmentNode.Right;
        Assert.That(catchCall.OperandNode, Is.InstanceOf<AstCall>());
        Assert.That(catchCall.HandlerNode, Is.InstanceOf<AstCall>());

        // 4. Block fallback in var decl: val c = getError() catch err -> { println(err); 42; };
        var catchBlock = (AstCatch)((AstVarDecl)stmts[3]).AssignmentNode.Right;
        Assert.That(catchBlock.HandlerNode, Is.InstanceOf<AstBlock>());
        Assert.That(((AstBlock)catchBlock.HandlerNode).ChildNodes.Count, Is.EqualTo(2));

        // 5. Precedence: 10 + (getError() catch err -> 5)
        var addExpr = (AstBinaryOp)((AstVarDecl)stmts[4]).AssignmentNode.Right;
        Assert.That(addExpr.Left, Is.InstanceOf<AstInteger>());
        Assert.That(addExpr.Right, Is.InstanceOf<AstCatch>());

        // 6. Chaining: getA() catch e1 -> (getB() catch e2 -> -1)
        var chainedOuter = (AstCatch)((AstVarDecl)stmts[5]).AssignmentNode.Right;
        Assert.That(chainedOuter.ErrorVarNode.Name, Is.EqualTo("e1"));
        Assert.That(chainedOuter.HandlerNode, Is.InstanceOf<AstCatch>());
        var chainedInner = (AstCatch)chainedOuter.HandlerNode;
        Assert.That(chainedInner.ErrorVarNode.Name, Is.EqualTo("e2"));
        Assert.That(chainedInner.HandlerNode, Is.InstanceOf<AstInteger>());
        Assert.That(((AstInteger)chainedInner.HandlerNode).Value, Is.EqualTo(-1));

        // 7. Block inside call argument: println(getError() catch err -> { 1; }, 2);
        var outerCall = (AstCall)stmts[6];
        Assert.That(outerCall.Arguments.Length, Is.EqualTo(2));
        Assert.That(outerCall.Arguments[0], Is.InstanceOf<AstCatch>());
    }

    [Test]
    public void CatchExpression_InvalidSyntax_ReportsSyntaxErrors()
    {
        string[] invalidSnippets =
        [
            "func main() { val a = getError() catch -> 0; }",
            "func main() { val a = getError() catch err 0; }",
            "func main() { val a = getError() catch err {}; }",
            "func main() { val a = getError() catch err ->; }",
            "func main() { val a = catch err -> 0; }",
            "func main() { catch err -> {} }",
        ];

        foreach (string snippet in invalidSnippets)
        {
            var bag = new DiagnosticBag();
            try
            {
                Bify.Parse(snippet, bag);
            }
            catch (BifyCompilationException)
            {
            }

            Assert.That(
                bag.Diagnostics.Any(d => d.Kind == DiagnosticKind.SYNTAX),
                Is.True,
                $"Expected SYNTAX error for: {snippet}");
        }
    }
}
