#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class UnionArcLeakTests : BifyTestBase
{
    [Test]
    public void UnionLeak_FunctionParameters_VarRvalueAndCallReturn()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func makeBox(v: i32) -> Box | i32 {
                return new Box(v);
            }
            func readUnion(u: Box | i32) -> i32 {
                switch (u) {
                    case Box as b { return b.v; }
                    case i32 as n { return n; }
                }
                return 0;
            }
            func main() -> i32 {
                mut u: Box | i32 = new Box(10);
                mut sum: i32 = 0;
                sum += readUnion(u);
                u = 5;
                sum += readUnion(u);
                sum += readUnion(new Box(7));
                sum += readUnion(makeBox(8));
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 30);
    }

    [Test]
    public void UnionLeak_ReturnForwardingAndDiscardedCallResult()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func makeBox(v: i32) -> Box | i32 {
                return new Box(v);
            }
            func forwardBox(v: i32) -> Box | i32 {
                return makeBox(v);
            }
            func main() -> i32 {
                makeBox(99);
                forwardBox(88);
                mut u: Box | i32 = forwardBox(12);
                mut res: i32 = 0;
                switch (u) {
                    case Box as b { res = b.v; }
                    case i32 as n { res = n; }
                }
                return res;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 12);
    }

    [Test]
    public void UnionLeak_ClassInstanceField_InitReassignAndDestructor()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class Holder {
                public mut u: Box | i32 = new Box(1);
                public constructor(v: i32) {
                    this.u = new Box(v);
                }
            }
            func main() -> i32 {
                mut h: Holder = new Holder(10);
                h.u = new Box(20);
                h.u = 5;
                h.u = new Box(15);
                mut res: i32 = 0;
                switch (h.u) {
                    case Box as b { res = b.v; }
                    case i32 as n { res = n; }
                }
                return res;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 15);
    }

    [Test]
    public void UnionLeak_StaticField_InitReassignAndCleanup()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class Store {
                public static mut s: Box | i32 = new Box(10);
            }
            func main() -> i32 {
                mut sum: i32 = 0;
                switch (Store.s) {
                    case Box as b { sum += b.v; }
                    case i32 as n { sum += n; }
                }
                Store.s = new Box(25);
                Store.s = 7;
                Store.s = new Box(13);
                switch (Store.s) {
                    case Box as b { sum += b.v; }
                    case i32 as n { sum += n; }
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 23);
    }

    [Test]
    public void UnionLeak_LoopsBreakContinueAndEarlyReturn()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func compute() -> i32 {
                mut sum: i32 = 0;
                mut i: i32 = 0;
                while (i < 6) {
                    mut u: Box | i32 = new Box(i + 1);
                    i++;
                    if (i == 2) {
                        u = 100;
                        continue;
                    }
                    if (i == 5) {
                        break;
                    }
                    switch (u) {
                        case Box as b {
                            sum += b.v;
                            if (b.v == 4) {
                                return sum;
                            }
                        }
                        case i32 as n { sum += n; }
                    }
                }
                return sum;
            }
            func main() -> i32 {
                return compute();
            }
            """;

        AssertExecution(code, "", expectedExitCode: 8);
    }

    [Test]
    public void UnionLeak_SwitchOnTemporaryUnionCall()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func makeBox(v: i32) -> Box | i32 {
                return new Box(v);
            }
            func main() -> i32 {
                mut res: i32 = 0;
                switch (makeBox(19)) {
                    case Box as b { res = b.v; }
                    case i32 as n { res = n; }
                }
                return res;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 19);
    }

    [Test]
    public void UnionLeak_NullAndStateTransitions_ArcPrimitiveSelfAssign()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func main() -> i32 {
                mut u: Box | i32 = new Box(10);
                u = u;
                u = null;
                u = 5;
                u = u;
                u = new Box(14);
                mut res: i32 = 0;
                switch (u) {
                    case Box as b { res = b.v; }
                    case i32 as n { res = n; }
                }
                return res;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 14);
    }

    [Test]
    public void UnionLeak_ArrayLiteralIndexAssignAndMutations()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func main() -> i32 {
                val shared: Box = new Box(4);
                mut existing: Box | i32 = new Box(6);
                mut arr: (Box | i32)[] = [shared, existing, new Box(10), 2];

                arr[2] = new Box(8);
                arr[3] = existing;
                arr[0] = 3;

                arr.add(existing);
                arr.insert(1, new Box(5));
                arr.remove(2);

                val sub: (Box | i32)[] = arr.slice(0, 5);
                mut sum: i32 = 0;
                mut i: i32 = 0;
                while (i < sub.len) {
                    switch (sub[i]) {
                        case Box as b { sum += b.v; }
                        case i32 as n { sum += n; }
                    }
                    i++;
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 28);
    }
}
