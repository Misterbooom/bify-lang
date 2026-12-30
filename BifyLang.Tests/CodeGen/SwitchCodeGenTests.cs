#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class SwitchCodeGenTests : BifyTestBase
{
    [Test]
    public void Switch_OnInt_WithRuntimeCase_ExecutesCorrectBranch()
    {
        const string code = """
            func getCase() -> i32 { return 7; }
            func pick(x: i32, a: i32) -> i32 {
                switch (x) {
                    case a { return 10; }
                    case getCase() { return 20; }
                    case 1 + 2 { return 30; }
                    default { return 40; }
                }
            }
            func main() -> i32 {
                val r1: i32 = pick(5, 5);
                val r2: i32 = pick(7, 5);
                val r3: i32 = pick(3, 5);
                val r4: i32 = pick(99, 5);
                return r1 + r2 + r3 + r4;
            }
            """;
        AssertExecution(code, "", expectedExitCode: 100);
    }

[Test]
    public void Switch_OnUnion_PatternMatch_ExecutesAndReleasesArcCleanly()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) {
                    this.v = v;
                }
            }
            func main() -> i32 {
                mut u: Box | i32 = new Box(15);
                mut sum: i32 = 0;

                switch (u) {
                    case Box as b {
                        u = 7;
                        sum += b.v;
                    }
                    case i32 as n {
                        sum += n;
                    }
                }

                switch (u) {
                    case Box as b {
                        sum += b.v;
                    }
                    case i32 as n {
                        sum += n;
                    }
                }

                u = new Box(20);
                switch (u) {
                    case i32 as n {
                        sum += n;
                    }
                    default {
                        sum += 3;
                    }
                }

                return sum;
            }
            """;
        AssertExecution(code, "", expectedExitCode: 25);
    }

    [Test]
    public void Switch_OnUnion_NonCastCase_FailsWithTypeError()
    {
        const string code = """
            func test() {
                mut u: i32 | float = 1;
                switch (u) {
                    case 1 { }
                }
            }
            """;
        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Switch_OnUnion_UnknownVariant_FailsWithTypeError()
    {
        const string code = """
            func test() {
                mut u: i32 | float = 1;
                switch (u) {
                    case bool as b { }
                }
            }
            """;
        AssertCompileError(code, DiagnosticKind.TYPE);
    }


}
