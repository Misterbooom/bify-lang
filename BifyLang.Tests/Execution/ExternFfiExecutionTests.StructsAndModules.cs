#nullable enable

namespace BifyLang.Tests.Execution;

public partial class ExternFfiExecutionTests
{
    [Test]
    public void E2E_NestedStruct_AndNestedFieldLValuePassing()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        struct Rect {
            val origin: Point;
            val size: Point;
        };

        extern func emit_i32(v: i32);
        extern func make_rect(origin: Point, size: Point) -> Rect;
        extern func rect_area(r: Rect) -> i32;
        extern func translate_rect(r: Rect, dx: i32, dy: i32) -> Rect;
        extern func record_rect(r: Rect);
        extern func point_sum(p: Point) -> i32;

        func main() -> i32 {
            unsafe {
                val origin = new Point(x: 1, y: 2);
                val size = new Point(x: 8, y: 5);
                val rect = make_rect(origin, size);
                val moved = translate_rect(rect, 4, 6);
                record_rect(moved);
                emit_i32(rect_area(moved));
                emit_i32(point_sum(moved.origin));
                emit_i32(point_sum(moved.size));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        5
        8
        8
        5
        40
        13
        13
        """);
    }

    [Test]
    public void E2E_NestedPointers_PointPtrPtr_ReadsAndRebinds()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        extern func emit_i32(v: i32);
        extern func sum_point_ptr_ptr(pp: Point**) -> i32;
        extern func rebind_point_ptr(pp: Point**, replacement: Point*);

        func main() -> i32 {
            unsafe {
                val p1 = new Point(x: 15, y: 20);
                val p2 = new Point(x: 100, y: 200);
                val ptrs: Point*[] = [ref p1 as Point*];
                emit_i32(sum_point_ptr_ptr(ptrs.raw));
                rebind_point_ptr(ptrs.raw, ref p2 as Point*);
                emit_i32(sum_point_ptr_ptr(ptrs.raw));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        35
        300
        """);
    }

    [Test]
    public void E2E_SelfReferentialAndMutualStructPointers_TraverseCleanly()
    {
        string code = """
        struct Node {
            val value: i32;
            val next: Node*;
        };

        struct Ping {
            val v: i32;
            mut pong: Pong*;
        };

        struct Pong {
            val v: i32;
            mut ping: Ping*;
        };

        extern func emit_i32(v: i32);
        extern func sum_node_list(head: Node) -> i32;
        extern func sum_ping_pong(p: Ping) -> i32;

        func main() -> i32 {
            unsafe {
                val n3 = new Node(value: 20, next: null);
                val n2 = new Node(value: 12, next: ref n3);
                val n1 = new Node(value: 10, next: ref n2);
                emit_i32(sum_node_list(n1));

                mut ping = new Ping(v: 7, pong: null);
                mut pong = new Pong(v: 15, ping: ref ping);
                ping.pong = ref pong;
                emit_i32(sum_ping_pong(ping));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        29
        """);
    }

    [Test]
    public void E2E_StructRValues_NewStructLiteralPassedDirectlyToExtern()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        struct BigStruct {
            val a: i64;
            val b: i64;
            val c: i64;
            val d: i64;
        };

        extern func emit_i32(v: i32);
        extern func emit_i64(v: i64);
        extern func point_sum(p: Point) -> i32;
        extern func big_sum(s: BigStruct) -> i64;

        func main() -> i32 {
            unsafe {
                emit_i32(point_sum(new Point(x: 10, y: 32)));
                emit_i64(big_sum(new BigStruct(a: 1, b: 2, c: 3, d: 4)));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        10
        """);
    }

    [Test]
    public void E2E_StructRValues_ExternStructReturnChainedIntoExtern()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        struct Rect {
            val origin: Point;
            val size: Point;
        };

        extern func emit_i32(v: i32);
        extern func make_point(x: i32, y: i32) -> Point;
        extern func add_points(a: Point, b: Point) -> Point;
        extern func point_sum(p: Point) -> i32;
        extern func make_rect(origin: Point, size: Point) -> Rect;
        extern func rect_area(r: Rect) -> i32;

        func main() -> i32 {
            unsafe {
                emit_i32(point_sum(make_point(15, 27)));
                emit_i32(point_sum(add_points(make_point(1, 2), new Point(x: 3, y: 4))));
                emit_i32(rect_area(make_rect(make_point(0, 0), make_point(8, 5))));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        10
        40
        """);
    }

    [Test]
    public void E2E_StructRValues_BifyFunctionStructReturnPassedToExtern()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        extern func emit_i32(v: i32);
        extern func point_sum(p: Point) -> i32;

        func buildPoint(a: i32, b: i32) -> Point {
            return new Point(x: a, y: b);
        }

        func main() -> i32 {
            unsafe {
                emit_i32(point_sum(buildPoint(19, 23)));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, "42");
    }

    [Test]
    public void E2E_StatefulVoidExtern_NamedArgsAndDefaultParams()
    {
        string code = """
        extern func emit_i32(v: i32);
        extern func sub_i32(a: i32, b: i32) -> i32;
        extern func reset_counter();
        extern func next_counter() -> i32;
        extern func step_counter(delta: i32 = 5) -> i32;

        func main() -> i32 {
            unsafe {
                emit_i32(sub_i32(b: 10, a: 52));
                reset_counter();
                emit_i32(next_counter());
                emit_i32(next_counter());
                emit_i32(step_counter());
                emit_i32(step_counter(delta: 3));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        1
        2
        7
        10
        """);
    }

    [Test]
    public void E2E_ExternInsideLoopsAndWithArcObjects_NoStackOrRefCountCorruption()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        class Holder {
            public static mut destroyed: i32 = 0;
            public mut pt: Point;

            public constructor(p: Point) {
                this.pt = p;
            }

            public destructor() {
                Holder.destroyed += 1;
            }
        }

        extern func emit_i32(v: i32);
        extern func make_point(x: i32, y: i32) -> Point;
        extern func point_sum(p: Point) -> i32;

        unsafe func runLoop() -> i32 {
            mut total: i32 = 0;
            mut i: i32 = 0;
            while (i < 50) {
                val p = make_point(i, 1);
                val h = new Holder(p);
                total += point_sum(h.pt);
                i += 1;
            }
            return total;
        }

        func main() -> i32 {
            unsafe {
                val sum = runLoop();
                emit_i32(sum);
                emit_i32(Holder.destroyed);
            }
            return 0;
        }
        """;

        // sum_{i=0..49} (i + 1) = 1275, 50 Holder instances destroyed
        AssertExternExecution(code, """
        1275
        50
        """);
    }

    [Test]
    public void E2E_CrossModule_PublicExternPrimitiveAndStructArg_AndDuplicateDecls()
    {
        var modules = new Dictionary<string, string>
        {
            ["ffi.bify"] = """
            public struct Point {
                mut x: i32;
                mut y: i32;
            };

            public extern func add_i32(a: i32, b: i32) -> i32;
            public extern func point_sum(p: Point) -> i32;
            """
        };

        string mainCode = """
        import "./ffi.bify";

        extern func emit_i32(v: i32);
        extern func point_sum(p: ffi.Point) -> i32;

        func main() -> i32 {
            unsafe {
                val p = new ffi.Point(x: 11, y: 31);
                emit_i32(ffi.add_i32(20, 22));
                emit_i32(ffi.point_sum(p));
                emit_i32(point_sum(p));
            }
            return 0;
        }
        """;

        AssertExternExecution(mainCode, """
        42
        42
        42
        """, extraModules: modules);
    }

    [Test]
    public void E2E_CrossModule_PublicExternStructReturn_ExecutesCorrectly()
    {
        var modules = new Dictionary<string, string>
        {
            ["ffi.bify"] = """
            public struct Point {
                mut x: i32;
                mut y: i32;
            };

            public extern func make_point(x: i32, y: i32) -> Point;
            """
        };

        string mainCode = """
        import "./ffi.bify";

        extern func emit_i32(v: i32);

        func main() -> i32 {
            unsafe {
                val p = ffi.make_point(19, 23);
                emit_i32(p.x + p.y);
            }
            return 0;
        }
        """;

        AssertExternExecution(mainCode, "42", extraModules: modules);
    }
}
