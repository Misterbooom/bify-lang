#nullable enable
using System.Diagnostics;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;

namespace BifyLang.Tests.Execution;

[TestFixture]
public partial class ExternFfiExecutionTests
{
    private string _fixtureDir = null!;
    private string _fixtureObjPath = null!;

    private const string SharedCFixture = """
    #include <stdbool.h>
    #include <stddef.h>
    #include <stdint.h>
    #include <stdio.h>

    /* Fixed-arity, non-variadic output helpers */
    static void write_u64_digits(uint64_t v) {
        char buf[32];
        int pos = 0;
        if (v == 0) {
            fputc('0', stdout);
            return;
        }
        while (v > 0) {
            buf[pos++] = (char)('0' + (v % 10));
            v /= 10;
        }
        while (pos > 0) {
            fputc(buf[--pos], stdout);
        }
    }

    void emit_i32(int32_t v) {
        if (v < 0) {
            fputc('-', stdout);
            write_u64_digits((uint64_t)(-(int64_t)v));
        } else {
            write_u64_digits((uint64_t)v);
        }
        fputc('\n', stdout);
    }

    void emit_i64(int64_t v) {
        if (v < 0) {
            fputc('-', stdout);
            write_u64_digits((uint64_t)(-(v + 1)) + 1ULL);
        } else {
            write_u64_digits((uint64_t)v);
        }
        fputc('\n', stdout);
    }

    void emit_u64(uint64_t v) {
        write_u64_digits(v);
        fputc('\n', stdout);
    }

    void emit_bool(bool v) {
        fputs(v ? "true\n" : "false\n", stdout);
    }

    void emit_f64_milli(double v) {
        int64_t scaled = (int64_t)(v >= 0.0 ? (v * 1000.0 + 0.5) : (v * 1000.0 - 0.5));
        emit_i64(scaled);
    }

    void emit_cstr(const char *s) {
        fputs(s ? s : "(null)", stdout);
        fputc('\n', stdout);
    }

    /* Struct definitions */
    typedef struct {
        int32_t x;
        int32_t y;
    } Point;

    typedef struct {
        bool flag;
        int32_t value;
        double weight;
    } Padded;

    typedef struct {
        int8_t a;
        int64_t b;
        bool c;
        int16_t d;
    } OddPadded;

    typedef struct {
        int64_t a;
        int64_t b;
        int64_t c;
        int64_t d;
    } BigStruct;

    typedef struct {
        Point origin;
        Point size;
    } Rect;

    typedef struct Node Node;
    struct Node {
        int32_t value;
        Node *next;
    };

    typedef struct Ping Ping;
    typedef struct Pong Pong;
    struct Ping {
        int32_t v;
        Pong *pong;
    };
    struct Pong {
        int32_t v;
        Ping *ping;
    };

    /* Primitives */
    int32_t add_i32(int32_t a, int32_t b) { return a + b; }
    int32_t sub_i32(int32_t a, int32_t b) { return a - b; }
    int64_t sub_i64(int64_t a, int64_t b) { return a - b; }
    uint64_t add_u64(uint64_t a, uint64_t b) { return a + b; }
    int32_t widen_i8_u8(int8_t a, uint8_t b) { return (int32_t)a + (int32_t)b; }
    float mul_f32(float a, float b) { return a * b; }
    double mul_f64(double a, double b) { return a * b; }
    bool negate_bool(bool v) { return !v; }

    /* Strings & pointers */
    uint64_t c_strlen(const char *s) {
        uint64_t n = 0;
        if (!s) return 0;
        while (s[n] != '\0') n++;
        return n;
    }

    int32_t sum_i32_array(const int32_t *ptr, int32_t len) {
        int32_t total = 0;
        for (int32_t i = 0; i < len; i++) total += ptr[i];
        return total;
    }

    void write_i32_out(int32_t *out, int32_t val) {
        if (out) *out = val;
    }

    int32_t read_i32_void_ptr(const void *p) {
        if (!p) return -1;
        return *(const int32_t *)p;
    }

    /* Small struct */
    int32_t point_sum(Point p) { return p.x + p.y; }

    Point make_point(int32_t x, int32_t y) {
        Point p = { x, y };
        return p;
    }

    Point default_point(void) {
        Point p = { 7, 13 };
        return p;
    }

    Point add_points(Point a, Point b) {
        Point res = { a.x + b.x, a.y + b.y };
        return res;
    }

    int32_t mutate_point_copy(Point p) {
        p.x += 100;
        p.y += 200;
        return p.x + p.y;
    }

    void scale_point_ptr(Point *p, int32_t factor) {
        if (!p) return;
        p->x *= factor;
        p->y *= factor;
    }

    /* Padded structs */
    double padded_score(Padded p) {
        return p.flag ? (p.value * p.weight) : -p.weight;
    }

    Padded make_padded(bool flag, int32_t value, double weight) {
        Padded p = { flag, value, weight };
        return p;
    }

    int64_t odd_padded_check(OddPadded p) {
        return (int64_t)p.a + p.b + (p.c ? 1000 : 0) + (int64_t)p.d;
    }

    OddPadded make_odd_padded(int8_t a, int64_t b, bool c, int16_t d) {
        OddPadded p = { a, b, c, d };
        return p;
    }

    /* Large struct */
    int64_t big_sum(BigStruct s) { return s.a + s.b + s.c + s.d; }

    BigStruct make_big(int64_t a, int64_t b, int64_t c, int64_t d) {
        BigStruct s = { a, b, c, d };
        return s;
    }

    BigStruct combine_big(BigStruct x, BigStruct y) {
        BigStruct r = { x.a + y.a, x.b + y.b, x.c + y.c, x.d + y.d };
        return r;
    }

    void record_big(BigStruct s) {
        emit_i64(s.a);
        emit_i64(s.b);
        emit_i64(s.c);
        emit_i64(s.d);
    }

    /* Nested struct */
    Rect make_rect(Point origin, Point size) {
        Rect r = { origin, size };
        return r;
    }

    int32_t rect_area(Rect r) { return r.size.x * r.size.y; }

    Rect translate_rect(Rect r, int32_t dx, int32_t dy) {
        r.origin.x += dx;
        r.origin.y += dy;
        return r;
    }

    void record_rect(Rect r) {
        emit_i32(r.origin.x);
        emit_i32(r.origin.y);
        emit_i32(r.size.x);
        emit_i32(r.size.y);
    }

    /* Nested pointer (Point**) */
    int32_t sum_point_ptr_ptr(Point **pp) {
        if (!pp || !*pp) return 0;
        return (*pp)->x + (*pp)->y;
    }

    void rebind_point_ptr(Point **pp, Point *replacement) {
        if (pp) *pp = replacement;
    }

    /* Self-referential & mutual struct pointers */
    int32_t sum_node_list(Node head) {
        int32_t total = head.value;
        Node *cur = head.next;
        while (cur) {
            total += cur->value;
            cur = cur->next;
        }
        return total;
    }

    int32_t sum_ping_pong(Ping p) {
        int32_t total = p.v;
        if (p.pong) {
            total += p.pong->v;
            if (p.pong->ping) {
                total += p.pong->ping->v;
            }
        }
        return total;
    }

    /* Stateful counter */
    static int32_t g_counter = 0;

    void reset_counter(void) { g_counter = 0; }
    int32_t next_counter(void) { return ++g_counter; }
    int32_t step_counter(int32_t delta) {
        g_counter += delta;
        return g_counter;
    }
    """;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _fixtureDir = Path.Combine(Path.GetTempPath(), $"bify_ffi_{Path.GetRandomFileName()}");
        Directory.CreateDirectory(_fixtureDir);

        string cPath = Path.Combine(_fixtureDir, "extern_fixture.c");
        _fixtureObjPath = Path.Combine(_fixtureDir, "extern_fixture.o");
        File.WriteAllText(cPath, SharedCFixture);

        using var clang = Process.Start(new ProcessStartInfo
        {
            FileName = "clang",
            ArgumentList = { "-Wall", "-Wextra", "-c", cPath, "-o", _fixtureObjPath },
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        Assert.That(clang, Is.Not.Null);
        string stderr = clang!.StandardError.ReadToEnd();
        clang.WaitForExit();
        Assert.That(clang.ExitCode, Is.EqualTo(0), $"Failed to compile C fixture:\n{stderr}");
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        if (Directory.Exists(_fixtureDir))
            Directory.Delete(_fixtureDir, true);
    }

    private (int ExitCode, string Stdout, string Stderr) RunExternBify(
        string bifyCode,
        Dictionary<string, string>? extraModules = null)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"bify_run_{Path.GetRandomFileName()}");
        Directory.CreateDirectory(tempDir);
        try
        {
            if (extraModules != null)
            {
                foreach (var (fileName, content) in extraModules)
                    File.WriteAllText(Path.Combine(tempDir, fileName), content);
            }

            string mainFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");
            File.WriteAllText(mainFile, bifyCode);

            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE, [_fixtureObjPath]);
            Assert.That(File.Exists(outFile), Is.True, "Compilation did not produce an executable.");

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = outFile,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.That(process, Is.Not.Null);
            string stdout = process!.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            Assert.That(process.WaitForExit(5000), Is.True, "Compiled test binary timed out.");
            return (process.ExitCode, stdout.Replace("\r\n", "\n").Trim(), stderr);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    private void AssertExternExecution(
        string bifyCode,
        string expectedStdout,
        int expectedExitCode = 0,
        Dictionary<string, string>? extraModules = null)
    {
        var (exitCode, stdout, stderr) = RunExternBify(bifyCode, extraModules);
        Assert.That(exitCode, Is.EqualTo(expectedExitCode), $"Unexpected exit code. Stderr:\n{stderr}");
        Assert.That(stdout, Is.EqualTo(expectedStdout.Replace("\r\n", "\n").Trim()));
    }

    [Test]
    public void E2E_Primitives_LValues_AllWidthsAndFloatBool()
    {
        string code = """
        extern func emit_i32(v: i32);
        extern func emit_i64(v: i64);
        extern func emit_u64(v: u64);
        extern func emit_f64_milli(v: double);
        extern func emit_bool(v: bool);

        extern func add_i32(a: i32, b: i32) -> i32;
        extern func sub_i64(a: i64, b: i64) -> i64;
        extern func add_u64(a: u64, b: u64) -> u64;
        extern func widen_i8_u8(a: i8, b: u8) -> i32;
        extern func mul_f32(a: float, b: float) -> float;
        extern func mul_f64(a: double, b: double) -> double;
        extern func negate_bool(v: bool) -> bool;

        func main() -> i32 {
            unsafe {
                val a: i32 = 19;
                val b: i32 = 23;
                val x64: i64 = (1000000 as i64) * 10000;
                val y64: i64 = (250000 as i64) * 10000;
                val u1: u64 = (500000 as u64) * (10000 as u64);
                val u2: u64 = 42;
                val s8: i8 = -10;
                val b8: u8 = 200;
                val f1: float = 1.5;
                val f2: float = 3.0;
                val d1: double = 2.5;
                val d2: double = 4.0;
                val flag: bool = true;

                emit_i32(add_i32(a, b));
                emit_i64(sub_i64(x64, y64));
                emit_u64(add_u64(u1, u2));
                emit_i32(widen_i8_u8(s8, b8));
                emit_f64_milli(mul_f32(f1, f2));
                emit_f64_milli(mul_f64(d1, d2));
                emit_bool(negate_bool(flag));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        7500000000
        5000000042
        190
        4500
        10000
        false
        """);
    }

    [Test]
    public void E2E_Primitives_RValues_ExpressionsNestedCallsAndPromotions()
    {
        string code = """
        extern func emit_i32(v: i32);
        extern func emit_i64(v: i64);
        extern func emit_f64_milli(v: double);
        extern func emit_bool(v: bool);

        extern func add_i32(a: i32, b: i32) -> i32;
        extern func sub_i64(a: i64, b: i64) -> i64;
        extern func mul_f64(a: double, b: double) -> double;
        extern func negate_bool(v: bool) -> bool;

        func main() -> i32 {
            unsafe {
                emit_i32(add_i32(10 + 5, 20 + 7));
                emit_i32(add_i32(add_i32(1, 2), add_i32(19, 20)));
                emit_i64(sub_i64(100, 58));
                emit_f64_milli(mul_f64(3, 2.5));
                emit_bool(negate_bool(7 > 3 && !false));
                emit_bool(negate_bool(2 > 9));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        42
        42
        42
        7500
        false
        true
        """);
    }

    [Test]
    public void E2E_StringsAndPointers_LValuesAndRValues()
    {
        string code = """
        extern func emit_i32(v: i32);
        extern func emit_u64(v: u64);
        extern func emit_cstr(s: i8*);

        extern func c_strlen(s: i8*) -> u64;
        extern func sum_i32_array(p: i32*, len: i32) -> i32;
        extern func write_i32_out(out: i32*, val_out: i32);
        extern func read_i32_void_ptr(p: ptr) -> i32;

        func main() -> i32 {
            unsafe {
                val msg = "Hello, World!";
                emit_u64(c_strlen(msg));
                emit_u64(c_strlen("rvalue"));
                emit_u64(c_strlen(null));
                emit_cstr("ok");

                val nums: i32[] = [1, 2, 3, 4, 5];
                emit_i32(sum_i32_array(nums.raw, 5));
                emit_i32(sum_i32_array([10, 20, 30, 40].raw, 4));

                val outBuf: i32[] = [0];
                write_i32_out(outBuf.raw, 77);
                emit_i32(outBuf[0]);

                emit_i32(read_i32_void_ptr(outBuf.raw as ptr));
                emit_i32(read_i32_void_ptr(null));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        13
        6
        0
        ok
        15
        100
        77
        77
        -1
        """);
    }

    [Test]
    public void E2E_SmallStruct_ReturnPassByValueCopySemanticsAndMutateByPtr()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        extern func emit_i32(v: i32);
        extern func make_point(x: i32, y: i32) -> Point;
        extern func add_points(a: Point, b: Point) -> Point;
        extern func point_sum(p: Point) -> i32;
        extern func mutate_point_copy(p: Point) -> i32;
        extern func scale_point_ptr(p: Point*, factor: i32);

        func main() -> i32 {
            unsafe {
                mut p1 = make_point(3, 4);
                val p2 = new Point(x: 10, y: 20);
                val p3 = add_points(p1, p2);
                emit_i32(point_sum(p3));

                // Passing by value must not mutate caller's p1
                emit_i32(mutate_point_copy(p1));
                emit_i32(p1.x);
                emit_i32(p1.y);

                // Mutating through pointer (implicit ref->Point* and explicit cast)
                scale_point_ptr(ref p1, 5);
                emit_i32(p1.x);
                emit_i32(p1.y);
                scale_point_ptr(ref p1 as Point*, 2);
                emit_i32(p1.x);
                emit_i32(p1.y);
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        37
        307
        3
        4
        15
        20
        30
        40
        """);
    }

    [Test]
    public void E2E_ZeroArgStructReturn_ExecutesCorrectly()
    {
        string code = """
        struct Point {
            mut x: i32;
            mut y: i32;
        };

        extern func emit_i32(v: i32);
        extern func default_point() -> Point;

        func main() -> i32 {
            unsafe {
                val p = default_point();
                emit_i32(p.x);
                emit_i32(p.y);
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        7
        13
        """);
    }

    [Test]
    public void E2E_PaddedStruct_AlignmentAndFieldOffsetsMatchC()
    {
        string code = """
        struct Padded {
            val flag: bool;
            val value: i32;
            val weight: double;
        };

        struct OddPadded {
            val a: i8;
            val b: i64;
            val c: bool;
            val d: i16;
        };

        extern func emit_f64_milli(v: double);
        extern func emit_i64(v: i64);
        extern func make_padded(flag: bool, value: i32, weight: double) -> Padded;
        extern func padded_score(p: Padded) -> double;
        extern func make_odd_padded(a: i8, b: i64, c: bool, d: i16) -> OddPadded;
        extern func odd_padded_check(p: OddPadded) -> i64;

        func main() -> i32 {
            unsafe {
                val pTrue = make_padded(true, 6, 1.5);
                val pFalse = make_padded(false, 6, 2.25);
                emit_f64_milli(padded_score(pTrue));
                emit_f64_milli(padded_score(pFalse));

                val bigB: i64 = (1000000 as i64) * 10000;
                val odd = make_odd_padded(-5, bigB, true, 300);
                emit_i64(odd_padded_check(odd));
                emit_i64(odd.b);
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        9000
        -2250
        10000001295
        10000000000
        """);
    }

    [Test]
    public void E2E_LargeStruct_SretAndStackPassingPreservesAllLanes()
    {
        string code = """
        struct BigStruct {
            val a: i64;
            val b: i64;
            val c: i64;
            val d: i64;
        };

        extern func emit_i64(v: i64);
        extern func make_big(a: i64, b: i64, c: i64, d: i64) -> BigStruct;
        extern func big_sum(s: BigStruct) -> i64;
        extern func combine_big(x: BigStruct, y: BigStruct) -> BigStruct;
        extern func record_big(s: BigStruct);

        func main() -> i32 {
            unsafe {
                val b1 = make_big(1, 2, 3, 4);
                val b2 = make_big(10, 20, 30, 40);
                val b3 = combine_big(b1, b2);
                record_big(b3);
                emit_i64(big_sum(b3));
            }
            return 0;
        }
        """;

        AssertExternExecution(code, """
        11
        22
        33
        44
        110
        """);
    }
}
