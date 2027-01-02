#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
[Category("E2E")]
public class UnionWideningAndTryExecutionTests : BifyTestBase
{
    [Test]
    public void UnionWidening_RemapsTagsAcrossInitAssignAndReturn_PreservesPayloads()
    {
        string code = """
        class Alpha {
            public val code: i32;
            public constructor(code: i32) {
                this.code = code;
            }
        }

        class Box {
            public val id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
        }

        func makeScalarOrPtr(usePtr: bool, buf: i32[]) -> i32 | i32* {
            if (usePtr) {
                return buf.raw;
            }
            return 42;
        }

        func widenViaReturn(u: Box | i32) -> Alpha | Box | bool | i32 | i32* {
            return u;
        }

        func readWidePayload(u: Alpha | Box | bool | i32 | i32*) -> i32 {
            switch (u) {
                case Alpha as a {
                    return a.code;
                }
                case Box as b {
                    return b.id;
                }
                case bool as flag {
                    if (flag) { return 1; }
                    return 0;
                }
                case i32 as n {
                    return n;
                }
                case i32* as p {
                    unsafe {
                        return p[0];
                    }
                }
            }
            return -1;
        }

        func main() -> i32 {
            val buf: i32[] = [91, 92];

            // Narrow (i32 | i32*): i32 -> tag 0, i32* -> tag 1
            val nInt: i32 | i32* = makeScalarOrPtr(false, buf);
            val nPtr: i32 | i32* = makeScalarOrPtr(true, buf);

            // Wide (Alpha | Box | bool | i32 | i32*):
            // Alpha -> 0, Box -> 1, bool -> 2, i32 -> 3, i32* -> 4
            mut wide: Alpha | Box | bool | i32 | i32* = nInt;
            val tWideInt: i32 = __bify_get_tag(wide);
            val vWideInt: i32 = readWidePayload(wide);

            wide = nPtr;
            val tWidePtr: i32 = __bify_get_tag(wide);
            val vWidePtr: i32 = readWidePayload(wide);

            // Narrow (Box | i32): Box -> tag 0, i32 -> tag 1
            val nBox: Box | i32 = new Box(77);
            val tNarrowBox: i32 = __bify_get_tag(nBox);
            val fromRet: Alpha | Box | bool | i32 | i32* = widenViaReturn(nBox);
            val tWideBox: i32 = __bify_get_tag(fromRet);
            val vWideBox: i32 = readWidePayload(fromRet);

            println(
                __bify_get_tag(nInt), "->", tWideInt, ":", vWideInt, "|",
                __bify_get_tag(nPtr), "->", tWidePtr, ":", vWidePtr, "|",
                tNarrowBox, "->", tWideBox, ":", vWideBox
            );
            return 0;
        }
        """;

        AssertExecution(code, "0->3:42|1->4:91|0->1:77");
    }

    [Test]
    public void UnionWidening_PreservesNegativeErrorTagsAndRemapsNonErrorTags()
    {
        string code = """
        error AppError {
            LoadError,
            ParseError,
        }

        error NetError {
            Timeout,
        }

        class Box {
            public val v: i32;
            public constructor(v: i32) {
                this.v = v;
            }
        }

        func produce(step: i32) -> AppError | i32 {
            if (step == 1) {
                return AppError.LoadError;
            }
            if (step == 2) {
                return AppError.ParseError;
            }
            return 123;
        }

        func main() -> i32 {
            val nErr1: AppError | i32 = produce(1);
            val nErr2: AppError | i32 = produce(2);
            val nOk: AppError | i32 = produce(0);

            // In AppError | i32: i32 is tag 0; errors carry negative tags (-1, -2)
            // In AppError | NetError | Box | bool | i32: Box -> 0, bool -> 1, i32 -> 2; errors stay -1, -2, -3
            val wErr1: AppError | NetError | Box | bool | i32 = nErr1;
            val wErr2: AppError | NetError | Box | bool | i32 = nErr2;
            val wOk: AppError | NetError | Box | bool | i32 = nOk;
            val wNet: AppError | NetError | Box | bool | i32 = NetError.Timeout;

            println(
                __bify_get_tag(nErr1), "->", __bify_get_tag(wErr1), "|",
                __bify_get_tag(nErr2), "->", __bify_get_tag(wErr2), "|",
                __bify_get_tag(nOk), "->", __bify_get_tag(wOk), "|",
                __bify_get_tag(wNet)
            );
            return 0;
        }
        """;

        AssertExecution(code, "-1->-1|-2->-2|0->2|-3");
    }

    [Test]
    public void Try_MultiPayloadErrorUnion_UnwrapsWidensTagsAndPropagatesErrorWithArcCleanup()
    {
        string code = """
        error AppError {
            LoadError,
            ElseError,
        }

        error NetError {
            Disconnected,
        }

        class Alpha {
            public val x: i32;
            public constructor(x: i32) {
                this.x = x;
            }
        }

        class Box {
            public static mut destroyed: i32 = 0;
            public val id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            public destructor() {
                Box.destroyed += 1;
            }
        }

        // Non-error slice after 'try' is (Box | i32 | i32*): Box -> 0, i32 -> 1, i32* -> 2
        func fetch(mode: i32, buf: i32[]) -> AppError | Box | i32 | i32* {
            if (mode == 0) {
                return new Box(55);
            }
            if (mode == 1) {
                return 88;
            }
            if (mode == 2) {
                return buf.raw;
            }
            return AppError.ElseError;
        }

        // Widens both 'try' success union and early-returned AppError into:
        // Alpha -> 0, Box -> 1, bool -> 2, i32 -> 3, i32* -> 4, errors -> negative
        func pipeline(mode: i32, buf: i32[], marker: i32[]) -> AppError | NetError | Alpha | Box | bool | i32 | i32* {
            val localGuard = new Box(900);
            val unwrapped: Box | i32 | i32* = try fetch(mode, buf);
            marker[0] += 10 + (localGuard.id - 900);
            val widened: AppError | NetError | Alpha | Box | bool | i32 | i32* = unwrapped;
            return widened;
        }

        func inspectVal(u: AppError | NetError | Alpha | Box | bool | i32 | i32*) -> i32 {
            switch (u) {
                case Box as b {
                    return b.id;
                }
                case i32 as n {
                    return n;
                }
                case i32* as p {
                    unsafe {
                        return p[0];
                    }
                }
                default {
                    return -999;
                }
            }
            return -999;
        }

        func main() -> i32 {
            val buf: i32[] = [321];
            val marker: i32[] = [0];

            val rBox = pipeline(0, buf, marker);
            val rInt = pipeline(1, buf, marker);
            val rPtr = pipeline(2, buf, marker);
            val rErr = pipeline(3, buf, marker);

            println(
                __bify_get_tag(rBox), ":", inspectVal(rBox), "|",
                __bify_get_tag(rInt), ":", inspectVal(rInt), "|",
                __bify_get_tag(rPtr), ":", inspectVal(rPtr), "|",
                __bify_get_tag(rErr), "|",
                marker[0], ",", Box.destroyed
            );
            return 0;
        }
        """;

        // 4 localGuard boxes + 1 returned Box (alive in rBox until main exits, so destroyed == 4 at println)
        AssertExecution(code, "1:55|3:88|4:321|-2|30,4");
    }

    [Test]
    public void Try_SinglePayloadErrorUnion_UnwrapsValueOnSuccessAndPropagatesWidenedError()
    {
        string code = """
        error MathError {
            DivByZero,
            NegativeInput,
        }

        error AppError {
            Unknown,
        }

        error AllErrors: AppError, MathError;

        class Ticket {
            public static mut cleaned: i32 = 0;
            public val amount: i32;
            public constructor(amount: i32) {
                this.amount = amount;
            }
            public destructor() {
                Ticket.cleaned += 1;
            }
        }

        func safeDiv(a: i32, b: i32) -> MathError | i32 {
            if (b == 0) {
                return MathError.DivByZero;
            }
            return a / b;
        }

        func makeTicket(v: i32) -> MathError | Ticket {
            if (v < 0) {
                return MathError.NegativeInput;
            }
            return new Ticket(v);
        }

        func compute(a: i32, b: i32, bonus: i32) -> AllErrors | i32 {
            val t: Ticket = try makeTicket(bonus);
            val q: i32 = try safeDiv(a, b);
            return q + t.amount;
        }

        func main() -> i32 {
            val ok = compute(20, 4, 7);
            val errDiv = compute(20, 0, 7);
            val errTicket = compute(20, 4, -5);

            mut okVal: i32 = -1;
            switch (ok) {
                case i32 as v {
                    okVal = v;
                }
                default {}
            }

            println(
                __bify_get_tag(ok), ":", okVal, "|",
                __bify_get_tag(errDiv), "|",
                __bify_get_tag(errTicket), "|",
                Ticket.cleaned
            );
            return 0;
        }
        """;

        AssertExecution(code, "0:12|-1|-2|2");
    }
}
