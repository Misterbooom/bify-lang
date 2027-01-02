#nullable enable
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using BifyLang.Tests.Infrastructure;
using LLVMSharp.Interop;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class EnumCodeGenTests : BifyTestBase
{
    [Test]
    public void Lexer_EnumKeyword_TokenizedAsEnum()
    {
        var tokens = Bify.Lex("enum SomeEnum { None = 0, }");
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.ENUM));
        Assert.That(tokens[0].Value, Is.EqualTo("enum"));
    }

    [Test]
    public void Parser_EnumWithExplicitValueAndTrailingComma_ProducesAstEnumOfAssignments()
    {
        var bag = new DiagnosticBag();
        var module = Bify.Parse("enum SomeEnum { None = 0, }", bag);

        Assert.That(bag.HasErrors, Is.False);
        var enumNode = module.ChildNodes.OfType<AstEnum>().Single();
        Assert.That(((AstIdentifier)enumNode.NameNode).Name, Is.EqualTo("SomeEnum"));

        var body = enumNode.BodyNode as AstBlock;
        Assert.That(body, Is.Not.Null);
        Assert.That(body!.ChildNodes, Has.Count.EqualTo(1));

        var member = body.ChildNodes[0] as AstAssignment;
        Assert.That(member, Is.Not.Null);
        Assert.That(((AstIdentifier)member!.Left).Name, Is.EqualTo("None"));
        Assert.That(member.Right, Is.InstanceOf<AstInteger>());
        Assert.That(((AstInteger)member.Right).Value, Is.EqualTo(0));
    }

    [Test]
    public void Parser_EnumWithImplicitMembers_ProducesAstEnumOfAssignments()
    {
        var bag = new DiagnosticBag();
        var module = Bify.Parse("enum SomeEnum { one, two, three }", bag);

        Assert.That(bag.HasErrors, Is.False);
        var enumNode = module.ChildNodes.OfType<AstEnum>().Single();
        Assert.That(((AstIdentifier)enumNode.NameNode).Name, Is.EqualTo("SomeEnum"));

        var body = enumNode.BodyNode as AstBlock;
        Assert.That(body, Is.Not.Null);
        Assert.That(body!.ChildNodes, Has.Count.EqualTo(3));

        string[] expectedNames = ["one", "two", "three"];
        for (int i = 0; i < expectedNames.Length; i++)
        {
            var member = body.ChildNodes[i] as AstAssignment;
            Assert.That(member, Is.Not.Null);
            Assert.That(((AstIdentifier)member!.Left).Name, Is.EqualTo(expectedNames[i]));
            Assert.That(member.Right, Is.Null);
        }
    }

    [Test]
    public void Compile_EnumTypeLayoutAndValues_RegistersI32EnumWithoutGlobals()
    {
        string code = """
        enum SomeEnum {
            None = 0,
            One,
            Two,
            Jump = 10,
            AfterJump,
            Neg = -3,
            AfterNeg,
            Alias = Jump,
            AfterAlias,
        }
        func pick() -> SomeEnum {
            return SomeEnum.Jump;
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var enumType = (EnumType)m.Context.TypeRegistry.GetBifyType("main.SomeEnum");
        Assert.That(enumType.FullName, Is.EqualTo("main.SomeEnum"));
        Assert.That(enumType.ModuleName, Is.EqualTo("main"));
        Assert.That(enumType.IsReference, Is.False);
        Assert.That(enumType.Type.Kind, Is.EqualTo(LLVMTypeKind.LLVMIntegerTypeKind));
        Assert.That(enumType.Type.IntWidth, Is.EqualTo(32u));
        Assert.That(m.Context.GetAbiSize(enumType.Type), Is.EqualTo(4ul));

        Assert.That(enumType.Members["None"].Value, Is.EqualTo(0));
        Assert.That(enumType.Members["One"].Value, Is.EqualTo(1));
        Assert.That(enumType.Members["Two"].Value, Is.EqualTo(2));
        Assert.That(enumType.Members["Jump"].Value, Is.EqualTo(10));
        Assert.That(enumType.Members["AfterJump"].Value, Is.EqualTo(11));
        Assert.That(enumType.Members["Neg"].Value, Is.EqualTo(-3));
        Assert.That(enumType.Members["AfterNeg"].Value, Is.EqualTo(-2));
        Assert.That(enumType.Members["Alias"].Value, Is.EqualTo(10));
        Assert.That(enumType.Members["AfterAlias"].Value, Is.EqualTo(11));

        Assert.That(m.Module.GetNamedGlobal("main.SomeEnum.None").Handle, Is.EqualTo(IntPtr.Zero));
        Assert.That(m.Module.GetNamedGlobal("main.SomeEnum.Jump").Handle, Is.EqualTo(IntPtr.Zero));
        Assert.That(m.Function("main.pick").PrintToString(), Does.Contain("ret i32 10"));
    }

    [Test]
    public void Compile_ImplicitAutoIncrementValues_StartAtZero()
    {
        string code = """
        enum SomeEnum {
            one,
            two,
            three
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var enumType = (EnumType)m.Context.TypeRegistry.GetBifyType("main.SomeEnum");
        Assert.That(enumType.Members["one"].Value, Is.EqualTo(0));
        Assert.That(enumType.Members["two"].Value, Is.EqualTo(1));
        Assert.That(enumType.Members["three"].Value, Is.EqualTo(2));
    }

    [Test]
    public void ExternFunc_WithEnumParamAndReturn_NeedsNoStructShimAndUsesDirectI32Abi()
    {
        string code = """
        enum SomeEnum {
            None = 0,
            Active = 1,
        }
        extern func f(e: SomeEnum) -> SomeEnum;
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        Assert.That(m.Context.ShimGenerator.Generate(), Is.Null);
        var fn = m.Function("f");
        Assert.That(fn.ParamsCount, Is.EqualTo(1u));
        Assert.That(fn.GetParam(0).TypeOf.Kind, Is.EqualTo(LLVMTypeKind.LLVMIntegerTypeKind));
        Assert.That(fn.GetParam(0).TypeOf.IntWidth, Is.EqualTo(32u));
    }

    [Test]
    public void DuplicateEnumNameInModule_RejectedWithNameError()
    {
        AssertCompileError("""
        enum Color { Red }
        enum Color { Blue }
        func main() {}
        """, DiagnosticKind.NAME);
    }

    [Test]
    public void DuplicateMemberNameInEnum_RejectedWithNameError()
    {
        AssertCompileError("""
        enum Color {
            Red,
            Green,
            Red
        }
        func main() {}
        """, DiagnosticKind.NAME);
    }

    [Test]
    public void UnknownEnumMember_RejectedWithAttributeError()
    {
        AssertCompileError("""
        enum SomeEnum { None = 0 }
        func main() {
            val e = SomeEnum.Unknown;
        }
        """, DiagnosticKind.ATTRIBUTE);
    }

    [TestCase("A = \"str\"", TestName = "NonConstantStringMemberValue_Rejected")]
    [TestCase("A = 1.5", TestName = "NonConstantFloatMemberValue_Rejected")]
    public void InvalidMemberConstantValue_RejectedWithTypeError(string memberDecl)
    {
        string code = $$"""
        enum BadEnum {
            {{memberDecl}}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void EnumInheritance_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum B { Y }
        enum A : B { X }
        func main() {}
        """, DiagnosticKind.TYPE);
    }

    [TestCase("static", TestName = "StaticEnumFlag_Rejected")]
    [TestCase("abstract", TestName = "AbstractEnumFlag_Rejected")]
    public void InvalidEnumFlag_RejectedWithAttributeError(string flag)
    {
        string code = $$"""
        {{flag}} enum E { A }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void AssigningToEnumConstant_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum SomeEnum { None = 0, One = 1 }
        func main() {
            SomeEnum.None = 1 as SomeEnum;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void ImplicitAssignmentBetweenDifferentEnums_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum EnumA { X }
        enum EnumB { Y }
        func main() {
            val a: EnumB = EnumA.X;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void ImplicitAssignmentBetweenDifferentModulesSameShortName_RejectedWithTypeError()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "modA.bify"), """
            public enum Color { Red, Green }
            """);

            File.WriteAllText(Path.Combine(tempDir, "modB.bify"), """
            public enum Color { Red, Blue }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./modA.bify";
            import "./modB.bify";

            func main() {
                val c: modB.Color = modA.Color.Red;
            }
            """);

            DiagnosticBag diagnostics = new();
            try
            {
                using var compiled = Bify.Compile(File.ReadAllText(mainFile), diagnostics, mainFile);
            }
            catch (BifyCompilationException)
            {
            }

            Assert.That(
                diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.TYPE),
                Is.True,
                $"Expected TYPE error, got: [{string.Join("; ", diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void ImplicitConversionBetweenEnumAndI32_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val x: i32 = SomeEnum.one;
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val e: SomeEnum = 0;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void EnumIncompatibleEqualityAndArithmetic_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum EnumA { X }
        enum EnumB { Y }
        func main() {
            val eq: bool = EnumA.X == EnumB.Y;
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val eq: bool = SomeEnum.one == 0;
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val sum = SomeEnum.one + SomeEnum.two;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void InvalidExplicitCastsWithEnum_RejectedWithCastError()
    {
        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val f = SomeEnum.one as float;
        }
        """, DiagnosticKind.CAST);

        AssertCompileError("""
        class Box {
            public mut v: i32;
        }
        enum SomeEnum { one, two }
        func main() {
            val e = new Box() as SomeEnum;
        }
        """, DiagnosticKind.CAST);
    }

    [Test]
    public void InstantiatingEnumWithNew_RejectedWithTypeError()
    {
        AssertCompileError("""
        enum SomeEnum { one, two }
        func main() {
            val e = new SomeEnum();
        }
        """, DiagnosticKind.TYPE);
    }

    [TestCase("private enum Secret { A }", TestName = "ExplicitPrivateEnum_CrossModule_Rejected")]
    [TestCase("enum Secret { A }", TestName = "ImplicitPrivateEnum_CrossModule_Rejected")]
    public void PrivateEnum_AccessedFromAnotherModule_RejectedWithAttributeError(string enumDecl)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.bify"), enumDecl);
            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./mod.bify";
            func main() {
                val x = mod.Secret.A;
            }
            """);

            DiagnosticBag diagnostics = new();
            try
            {
                using var compiled = Bify.Compile(File.ReadAllText(mainFile), diagnostics, mainFile);
            }
            catch (BifyCompilationException)
            {
            }

            Assert.That(
                diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.ATTRIBUTE),
                Is.True,
                $"Expected ATTRIBUTE error, got: [{string.Join("; ", diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void VisibilityLeak_PrivateEnumInPublicApi_RejectedWithAttributeError()
    {
        AssertCompileError("""
        private enum Secret { A }
        public func leakReturn() -> Secret {
            return Secret.A;
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);

        AssertCompileError("""
        private enum Secret { A }
        public func leakParam(s: Secret) {}
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);

        AssertCompileError("""
        private enum Secret { A }
        public class Api {
            public mut s: Secret;
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);

        AssertCompileError("""
        private enum Secret { A }
        public class Api {
            public func leakMethod() -> Secret {
                return Secret.A;
            }
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Parser_ErrorSetWithParentsAndSemicolon_ProducesAstEnumWithParentNodes()
    {
        var bag = new DiagnosticBag();
        var module = Bify.Parse("error ErrorSet: AppError, ShittyError;", bag);

        Assert.That(bag.HasErrors, Is.False);
        var errorNode = module.ChildNodes.OfType<AstEnum>().Single();
        Assert.That(errorNode.IsError, Is.True);
        Assert.That(((AstIdentifier)errorNode.NameNode).Name, Is.EqualTo("ErrorSet"));

        Assert.That(errorNode.ParentNodes.Select(n => ((AstIdentifier)n).Name), Is.EqualTo(new[] { "AppError", "ShittyError" }));

        var body = errorNode.BodyNode as AstBlock;
        Assert.That(body, Is.Not.Null);
        Assert.That(body!.ChildNodes, Is.Empty);
    }

    [Test]
    public void Compile_ComposedErrorSet_MergesMembersAndPreservesTags()
    {
        string code = """
        error ErrorSet: AppError, ShittyError;
        error Extended: ErrorSet, AppError {
            Extra,
        }
        error AppError {
            LoadError,
            ElseError,
        }
        error ShittyError {
            Abracabra,
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var appError = (EnumType)m.Context.TypeRegistry.GetBifyType("main.AppError");
        var shittyError = (EnumType)m.Context.TypeRegistry.GetBifyType("main.ShittyError");
        var errorSet = (EnumType)m.Context.TypeRegistry.GetBifyType("main.ErrorSet");
        var extended = (EnumType)m.Context.TypeRegistry.GetBifyType("main.Extended");

        Assert.That(appError.IsSubErrorOf(errorSet), Is.True);
        Assert.That(shittyError.IsSubErrorOf(errorSet), Is.True);
        Assert.That(appError.IsSubErrorOf(extended), Is.True);
        Assert.That(shittyError.IsSubErrorOf(extended), Is.True);
        Assert.That(errorSet.IsSubErrorOf(extended), Is.True);
        Assert.That(errorSet.IsSubErrorOf(appError), Is.False);

        Assert.That(errorSet.Members["LoadError"].Value, Is.EqualTo(appError.Members["LoadError"].Value));
        Assert.That(errorSet.Members["ElseError"].Value, Is.EqualTo(appError.Members["ElseError"].Value));
        Assert.That(errorSet.Members["Abracabra"].Value, Is.EqualTo(shittyError.Members["Abracabra"].Value));
        Assert.That(extended.Members.ContainsKey("Extra"), Is.True);
        Assert.That(extended.Members["Extra"].Value, Is.Not.EqualTo(appError.Members["LoadError"].Value));
    }

    [Test]
    public void ErrorSet_InvalidComposition_RejectedWithExpectedDiagnostics()
    {
        AssertCompileError("""
        error SelfLoop: SelfLoop;
        func main() {}
        """, DiagnosticKind.CIRCULAR_INHERITANCE);

        AssertCompileError("""
        error A: B;
        error B: A;
        func main() {}
        """, DiagnosticKind.CIRCULAR_INHERITANCE);

        AssertCompileError("""
        enum Plain { One }
        error Bad: Plain;
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        error Bad: i32;
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        error A { Dup }
        error B { Dup }
        error C: A, B;
        func main() {}
        """, DiagnosticKind.NAME);

        AssertCompileError("""
        error A { One }
        error B { Two }
        error Set: A, B;
        func narrow(e: Set) -> A {
            return e;
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        error A { One }
        error B { Two }
        func cmp() -> bool {
            return A.One == B.Two;
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("error Empty:;", DiagnosticKind.SYNTAX);
        AssertCompileError("error Trailing: A, ;", DiagnosticKind.SYNTAX);
        AssertCompileError("error Bodyless;", DiagnosticKind.SYNTAX);
    }

    [Test]
    public void TryExpression_InvalidOperandTypes_RejectedWithTypeErrors()
    {
        AssertCompileError("""
        func f() -> i32 {
            return try 42;
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        error E1 { A }
        error E2 { B }
        func getErr() -> E1 | E2 {
            return E1.A;
        }
        func f() -> E1 | E2 {
            val x = try getErr();
            return E1.A;
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        error E1 { A }
        error E2 { B }
        func getE1() -> E1 | i32 {
            return 1;
        }
        func f() -> E2 | i32 {
            val x = try getE1();
            return x;
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }
}
