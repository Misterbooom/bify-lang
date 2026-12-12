#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
[Category("E2E")]
public class ArcLeakTests : BifyTestBase
{
    private const string LeakCounterExterns = """
        extern func gc_getLiveObjects() -> i64;
        extern func gc_getLiveBlocks() -> i64;
        """;

    private static void AssertLeakDetected(
        string code,
        long expectedLiveObjects,
        long expectedLiveBlocks,
        string expectedStdout = "")
    {
        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(
            result.ExitCode,
            Is.EqualTo(99),
            $"Expected leak detector exit code 99. Stdout:\n{result.Stdout}\nStderr:\n{result.Stderr}");
        Assert.That(
            result.Stderr,
            Does.Contain($"live_objects={expectedLiveObjects}, live_blocks={expectedLiveBlocks}"));
        Assert.That(result.Stdout.Trim(), Is.EqualTo(expectedStdout.Trim()));
    }

    // =========================================================================
    // Live Counters Inspection via extern (Objects, Weak Blocks, Arrays)
    // =========================================================================

    [Test]
    public void E2E_Counters_ObjectLifecycle_IncrementsAndDecrementsToZero()
    {
        string code = LeakCounterExterns + """
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            unsafe {
                printf("%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                if (true) {
                    val a: Box = new Box(1);
                    val b: Box = new Box(2);
                    printf("%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
                printf("%lld,%lld\n", gc_getLiveObjects(), gc_getLiveBlocks());
            }
            return 0;
        }
        """;

        AssertExecution(code, "0,0;2,2;0,0");
    }

    [Test]
    public void E2E_Counters_DanglingWeakRef_HasZeroObjectsAndOneBlock()
    {
        string code = LeakCounterExterns + """
        class Node {
            public mut id: i32;
            public constructor(id: i32) { this.id = id; }
            public destructor() {
                unsafe {
                    printf("dtor:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
            }
        }

        func main() -> i32 {
            weak mut w: Node = null;
            if (true) {
                val n: Node = new Node(7);
                w = n;
                unsafe {
                    printf("alive:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
            }
            unsafe {
                printf("weak:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
            }
            w = null;
            unsafe {
                printf("freed:%lld,%lld\n", gc_getLiveObjects(), gc_getLiveBlocks());
            }
            return 0;
        }
        """;

        AssertExecution(code, "alive:1,1;dtor:0,1;weak:0,1;freed:0,0");
    }

    [Test]
    public void E2E_Counters_ArraysGrowRemoveSliceAndWeak_TracksAllBlocks()
    {
        string code = LeakCounterExterns + """
        class Item {
            public mut id: i32;
            public constructor(id: i32) { this.id = id; }
        }

        func main() -> i32 {
            weak mut weakArr: i32[] = null;
            if (true) {
                mut nums: i32[] = [1, 2];
                weakArr = nums;
                unsafe {
                    printf("arr:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
                nums.add(3);
                nums.add(4);
                nums.add(5);
                val emptySlice: i32[] = nums.slice(2, 2);
                unsafe {
                    printf("emptySlice:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
                emptySlice.add(99);
                unsafe {
                    printf("grownSlice:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
                mut items: Item[] = [new Item(1), new Item(2)];
                items.add(new Item(3));
                items.remove(1);
                val subItems: Item[] = items.slice(0, 2);
                unsafe {
                    printf("items:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
                }
            }
            unsafe {
                printf("afterScope:%lld,%lld;", gc_getLiveObjects(), gc_getLiveBlocks());
            }
            weakArr = null;
            unsafe {
                printf("final:%lld,%lld\n", gc_getLiveObjects(), gc_getLiveBlocks());
            }
            return 0;
        }
        """;

        // arr: 1 ArrayReference + 1 data buffer -> (1, 2)
        // emptySlice: +1 ArrayReference, data == NULL -> (2, 3)
        // grownSlice: realloc(NULL, ...) allocates buffer -> (2, 4)
        // items: +1 ArrayRef + 1 data + 2 Item + subItems (+1 ArrayRef + 1 data) -> (6, 10)
        // afterScope: only weakArr control block remains (its data was freed by array dtor) -> (0, 1)
        // final: weakArr = null frees control block -> (0, 0)
        AssertExecution(code, "arr:1,2;emptySlice:2,3;grownSlice:2,4;items:6,10;afterScope:0,1;final:0,0");
    }

    // =========================================================================
    // Real Leak Detection (BIFY_LEAK_CHECK=1 -> exit 99, stderr only)
    // =========================================================================

    [Test]
    public void E2E_LeakDetector_StrongReferenceCycle_Exits99AndLogsToStderr()
    {
        string code = """
        class Node {
            public mut next: Node;
            public constructor() {
                this.next = null;
            }
        }

        func main() -> i32 {
            val a: Node = new Node();
            val b: Node = new Node();
            a.next = b;
            b.next = a;
            printf("done\n");
            return 0;
        }
        """;

        AssertLeakDetected(code, expectedLiveObjects: 2, expectedLiveBlocks: 2, expectedStdout: "done");
    }

    [Test]
    public void E2E_LeakDetector_DisabledWithoutEnvFlag_DoesNotChangeNormalExit()
    {
        string code = """
        class Node {
            public mut next: Node;
            public constructor() {
                this.next = null;
            }
        }

        func main() -> i32 {
            val a: Node = new Node();
            val b: Node = new Node();
            a.next = b;
            b.next = a;
            printf("normal\n");
            return 0;
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: false);
        Assert.That(result.ExitCode, Is.EqualTo(0), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout.Trim(), Is.EqualTo("normal"));
        Assert.That(result.Stderr, Is.Empty);
    }

    [Test]
    public void E2E_LeakDetector_SelfReferenceCycle_Exits99WithOneObjectAndOneBlock()
    {
        string code = """
        class SelfNode {
            public mut selfRef: SelfNode;
            public constructor() {
                this.selfRef = null;
            }
        }

        func main() -> i32 {
            val n: SelfNode = new SelfNode();
            n.selfRef = n;
            return 0;
        }
        """;

        AssertLeakDetected(code, expectedLiveObjects: 1, expectedLiveBlocks: 1);
    }

    [Test]
    public void E2E_LeakDetector_CycleThroughArray_ReportsObjectArrayAndBufferLeak()
    {
        string code = """
        class Container {
            public mut items: Container[];
            public constructor() {
                val empty: Container[] = [];
                this.items = empty;
            }
        }

        func main() -> i32 {
            val c: Container = new Container();
            c.items.add(c);
            return 0;
        }
        """;

        // Leaked: 1 Container + 1 ArrayReference = 2 live objects;
        //         1 Container + 1 ArrayReference + 1 data buffer = 3 live blocks.
        AssertLeakDetected(code, expectedLiveObjects: 2, expectedLiveBlocks: 3);
    }

    [Test]
    public void E2E_LeakDetector_StaticFieldCycleClearedBeforeExit_StillDetected()
    {
        string code = """
        class Link {
            public mut peer: Link;
            public constructor() { this.peer = null; }
        }

        class Holder {
            public static mut head: Link = null;
        }

        func main() -> i32 {
            val a: Link = new Link();
            val b: Link = new Link();
            a.peer = b;
            b.peer = a;
            Holder.head = a;
            Holder.head = null;
            return 0;
        }
        """;

        AssertLeakDetected(code, expectedLiveObjects: 2, expectedLiveBlocks: 2);
    }

    [Test]
    public void E2E_LeakDetector_LeakedRawBlockOnly_ZeroObjectsOneBlock_Exits99()
    {
        string code = """
        extern func __bify_raw_alloc(size: u64) -> ptr;

        func main() -> i32 {
            unsafe {
                val leaked: ptr = __bify_raw_alloc(16);
            }
            return 0;
        }
        """;

        AssertLeakDetected(code, expectedLiveObjects: 0, expectedLiveBlocks: 1);
    }

    // =========================================================================
    // Clean ARC Scenarios (No False Positives with BIFY_LEAK_CHECK=1)
    // =========================================================================

    [Test]
    public void E2E_LeakDetector_WeakBackReferenceBreaksCycle_Exits0()
    {
        string code = """
        class Child {
            public weak mut parent: Parent;
            public constructor(p: Parent) {
                this.parent = p;
            }
        }

        class Parent {
            public mut child: Child;
            public constructor() {
                this.child = null;
            }
        }

        func main() -> i32 {
            val p: Parent = new Parent();
            val c: Child = new Child(p);
            p.child = c;
            printf("ok\n");
            return 0;
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(0), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout.Trim(), Is.EqualTo("ok"));
        Assert.That(result.Stderr, Is.Empty);
    }

    [Test]
    public void E2E_LeakDetector_StaticObjectAndArrayFields_CleanedUpBeforeDestructor()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) { this.id = id; }
        }

        class Registry {
            public static mut single: Item = new Item(1);
            public static mut list: Item[] = [new Item(2), new Item(3)];
        }

        func main() -> i32 {
            printf("%d,%d\n", Registry.single.id, Registry.list[1].id);
            return 0;
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(0), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout.Trim(), Is.EqualTo("1,3"));
        Assert.That(result.Stderr, Is.Empty);
    }

    // =========================================================================
    // Panics with Live Objects & Unflushed Stdout (fflush(NULL) + _exit(1))
    // =========================================================================

    [Test]
    public void E2E_Panic_NullDerefWithLiveObjectsAndUnflushedStdout_FlushesAndDoesNotReportLeak()
    {
        string code = """
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            val live: Box = new Box(42);
            printf("buffered-null");
            val nilBox: Box = null;
            return nilBox.x + live.x;
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout, Is.EqualTo("buffered-null"));
        Assert.That(result.Stderr, Does.Contain("null pointer dereference"));
        Assert.That(result.Stderr, Does.Not.Contain("ARC memory leak detected"));
    }

    [Test]
    public void E2E_Panic_DivByZeroWithLiveObjectsAndUnflushedStdout_FlushesAndDoesNotReportLeak()
    {
        string code = """
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            val live: Box = new Box(10);
            printf("buffered-div0");
            val zero: i32 = 0;
            return live.x / zero;
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout, Is.EqualTo("buffered-div0"));
        Assert.That(result.Stderr, Does.Contain("division by zero"));
        Assert.That(result.Stderr, Does.Not.Contain("ARC memory leak detected"));
    }

    [Test]
    public void E2E_Panic_ArrayOutOfBoundsWithLiveObjectsAndUnflushedStdout_FlushesAndDoesNotReportLeak()
    {
        string code = """
        func main() -> i32 {
            val arr: i32[] = [1, 2, 3];
            printf("buffered-oob");
            return arr[10];
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout, Is.EqualTo("buffered-oob"));
        Assert.That(result.Stderr, Does.Contain("array index out of bounds"));
        Assert.That(result.Stderr, Does.Not.Contain("ARC memory leak detected"));
    }

    [Test]
    public void E2E_Panic_ArraySliceOutOfBoundsWithLiveObjectsAndUnflushedStdout_FlushesAndDoesNotReportLeak()
    {
        string code = """
        func main() -> i32 {
            val arr: i32[] = [1, 2, 3];
            printf("buffered-slice");
            val bad: i32[] = arr.slice(0, 10);
            return bad[0];
        }
        """;

        var result = NativeRunner.Run(code, leakCheck: true);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Stderr:\n{result.Stderr}");
        Assert.That(result.Stdout, Is.EqualTo("buffered-slice"));
        Assert.That(result.Stderr, Does.Contain("array slice out of bounds"));
        Assert.That(result.Stderr, Does.Not.Contain("ARC memory leak detected"));
    }
}
