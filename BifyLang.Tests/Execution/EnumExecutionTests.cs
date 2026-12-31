#nullable enable
using System.Diagnostics;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
public class EnumExecutionTests : BifyTestBase
{
    [Test]
    public void EnumValues_ImplicitExplicitNegativeTrailingComma_PrintAndExitCode()
    {
        string code = """
        enum Basic {
            one,
            two,
            three
        }

        enum Sparse {
            None = 0,
            Neg = -3,
            NextNeg,
            High = 25,
            AfterHigh,
        }

        func main() -> i32 {
            println(
                Basic.one as i32, ",",
                Basic.two as i32, ",",
                Basic.three as i32, "|",
                Sparse.None as i32, ",",
                Sparse.Neg as i32, ",",
                Sparse.NextNeg as i32, ",",
                Sparse.High as i32, ",",
                Sparse.AfterHigh as i32
            );
            return Sparse.AfterHigh as i32;
        }
        """;

        AssertExecution(code, "0,1,2|0,-3,-2,25,26", expectedExitCode: 26);
    }

    [Test]
    public void EnumLocalsReassignmentFunctionsAndDefaultParams_ExecuteCorrectly()
    {
        string code = """
        enum Level {
            one,
            two,
            three
        }

        func bump(e: Level = Level.two) -> Level {
            if (e == Level.one) {
                return Level.two;
            }
            if (e == Level.two) {
                return Level.three;
            }
            return Level.one;
        }

        func main() -> i32 {
            mut e: Level = Level.one;
            val a: i32 = e as i32;
            e = Level.three;
            val b: i32 = e as i32;
            val c: i32 = bump(Level.one) as i32;
            val d: i32 = bump() as i32;
            println(a, ",", b, ",", c, ",", d);
            return 0;
        }
        """;

        AssertExecution(code, "0,2,1,2", expectedExitCode: 0);
    }

    [Test]
    public void EnumComparisonsAndSwitch_ExecuteCorrectBranches()
    {
        string code = """
        enum SomeEnum {
            one,
            two,
            three
        }

        func classify(e: SomeEnum) -> i32 {
            switch (e) {
                case SomeEnum.one {
                    return 10;
                }
                case SomeEnum.two {
                    return 20;
                }
                default {
                    return 30;
                }
            }
        }

        func main() -> i32 {
            val a: SomeEnum = SomeEnum.one;
            val b: SomeEnum = SomeEnum.two;
            mut flags: i32 = 0;

            if (a == SomeEnum.one) {
                flags += 1;
            }
            if (a != b) {
                flags += 2;
            }
            if (b == SomeEnum.one) {
                flags += 100;
            }
            if (a != SomeEnum.one) {
                flags += 100;
            }

            println(flags, "|", classify(SomeEnum.one), ",", classify(SomeEnum.two), ",", classify(SomeEnum.three));
            return 0;
        }
        """;

        AssertExecution(code, "3|10,20,30", expectedExitCode: 0);
    }

    [Test]
    public void EnumExplicitCasts_IntegerWidthsAndEnumToEnum_ExecuteCorrectly()
    {
        string code = """
        enum EnumA {
            Zero = 0,
            Seven = 7,
            Neg = -2,
        }

        enum EnumB {
            Alpha = 0,
            Beta = 7,
            Gamma = 42,
        }

        func main() -> i32 {
            val toI32: i32 = EnumA.Seven as i32;
            val fromI32: EnumA = 7 as EnumA;
            val toI64: i64 = EnumA.Neg as i64;
            val toU8: u8 = EnumA.Seven as u8;
            val small: i8 = 7 as i8;
            val fromI8: EnumA = small as EnumA;
            val cross: EnumB = EnumA.Seven as EnumB;

            mut ok: i32 = 0;
            if (fromI32 == EnumA.Seven) { ok += 1; }
            if (fromI8 == EnumA.Seven) { ok += 1; }
            if (cross == EnumB.Beta) { ok += 1; }

            println(toI32, ",", toI64, ",", toU8, ",", cross as i32, ",", ok);
            return 0;
        }
        """;

        AssertExecution(code, "7,-2,7,7,3", expectedExitCode: 0);
    }

    [Test]
    public void EnumInStructClassStaticFieldArrayAndUnion_ExecutesWithZeroLeaks()
    {
        string code = """
        enum SomeEnum {
            one,
            two,
            three
        }

        struct Packet {
            mut kind: SomeEnum;
            val payload: i32;
        }

        class Holder {
            public static mut DefaultKind: SomeEnum = SomeEnum.two;
            public mut kind: SomeEnum;

            public constructor(kind: SomeEnum) {
                this.kind = kind;
            }
        }

        func evalUnion(u: SomeEnum | i32) -> i32 {
            switch (u) {
                case SomeEnum as e {
                    return (e as i32) * 10 + 1;
                }
                case i32 as n {
                    return n;
                }
            }
            return -1;
        }

        func main() -> i32 {
            val pkt = new Packet(kind: SomeEnum.three, payload: 99);
            val holder = new Holder(SomeEnum.one);

            mut arr: SomeEnum[] = [SomeEnum.one, SomeEnum.two];
            arr.add(SomeEnum.three);

            val u1: SomeEnum | i32 = SomeEnum.two;
            val u2: SomeEnum | i32 = 42;

            println(
                pkt.kind as i32, ",",
                pkt.payload, "|",
                holder.kind as i32, ",",
                Holder.DefaultKind as i32, "|",
                arr[0] as i32, ",",
                arr[1] as i32, ",",
                arr[2] as i32, "|",
                evalUnion(u1), ",",
                evalUnion(u2)
            );
            return 0;
        }
        """;

        AssertExecution(code, "2,99|0,1|0,1,2|11,42", expectedExitCode: 0);
    }

    [Test]
    public void CrossModulePublicEnum_ReadPassReturnAndCastAcrossModules_ExecutesCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.bify"), """
            public enum Color {
                Red = 1,
                Green = 2,
                Blue = 4
            }

            public func score(c: Color) -> i32 {
                switch (c) {
                    case Color.Red { return 10; }
                    case Color.Green { return 20; }
                    case Color.Blue { return 30; }
                    default { return 0; }
                }
            }
            """);

            File.WriteAllText(Path.Combine(tempDir, "other.bify"), """
            public enum Shade {
                Dark = 1,
                Mid = 2,
                Bright = 4
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");
            File.WriteAllText(mainFile, """
            import "./mod.bify";
            import "./other.bify";

            func main() -> i32 {
                val g: mod.Color = mod.Color.Green;
                val s: i32 = mod.score(mod.Color.Blue);
                val castShade: other.Shade = mod.Color.Blue as other.Shade;
                println(g as i32, ",", s, ",", castShade as i32);
                return 0;
            }
            """);

            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);

            var result = RunExecutableWithLeakCheck(outFile);
            Assert.That(result.ExitCode, Is.EqualTo(0), $"Stderr: {result.Stderr}");
            Assert.That(result.Stdout.Trim(), Is.EqualTo("2,30,4"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void ExternCAbi_EnumAndStructWithEnumField_LinksAndExecutesWithZeroLeaks()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string cFile = Path.Combine(tempDir, "enum_ffi.c");
            string objFile = Path.Combine(tempDir, "enum_ffi.o");
            string bifyFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");

            File.WriteAllText(cFile, """
            #include <stdint.h>

            typedef enum {
                MODE_IDLE = 0,
                MODE_FAST = 5,
                MODE_TURBO = 9
            } CMode;

            typedef struct {
                CMode mode;
                int32_t scale;
            } CPacket;

            CMode next_mode(CMode m) {
                if (m == MODE_IDLE) return MODE_FAST;
                if (m == MODE_FAST) return MODE_TURBO;
                return MODE_IDLE;
            }

            int32_t eval_packet(CPacket p, CMode bonus) {
                return ((int32_t)p.mode * p.scale) + (int32_t)bonus;
            }
            """);

            using (var clang = Process.Start(new ProcessStartInfo
            {
                FileName = "clang",
                ArgumentList = { "-c", cFile, "-o", objFile },
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                Assert.That(clang, Is.Not.Null);
                string clangErr = clang!.StandardError.ReadToEnd();
                clang.WaitForExit();
                Assert.That(clang.ExitCode, Is.EqualTo(0), clangErr);
            }

            File.WriteAllText(bifyFile, """
            enum CMode {
                Idle = 0,
                Fast = 5,
                Turbo = 9
            }

            struct CPacket {
                val mode: CMode;
                val scale: i32;
            }

            extern func next_mode(m: CMode) -> CMode;
            extern func eval_packet(p: CPacket, bonus: CMode) -> i32;

            func main() -> i32 {
                unsafe {
                    val m1: CMode = next_mode(CMode.Idle);
                    val m2: CMode = next_mode(m1);
                    val m3: CMode = next_mode(m2);
                    val pkt = new CPacket(mode: m1, scale: 4);
                    val score: i32 = eval_packet(pkt, m2);
                    println(m1 as i32, ",", m2 as i32, ",", m3 as i32, "|", score);
                }
                return 0;
            }
            """);

            CompilationHelper.CompileFile(bifyFile, outFile, CompilerFlags.NONE, [objFile]);
            Assert.That(File.Exists(outFile), Is.True);

            var result = RunExecutableWithLeakCheck(outFile);
            Assert.That(result.ExitCode, Is.EqualTo(0), $"Stderr: {result.Stderr}");
            Assert.That(result.Stdout.Trim(), Is.EqualTo("5,9,0|29"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void ErrorSetComposition_WideningUnionSwitchAndComparisons_ExecuteCorrectly()
    {
        string code = """
        error AppError {
            LoadError,
            ElseError,
        }

        error ShittyError {
            Abracabra,
        }

        error ErrorSet: AppError, ShittyError;

        error ExtendedError: ErrorSet {
            ExtraError,
        }

        func produce(kind: i32) -> ErrorSet | i32 {
            if (kind == 1) {
                return AppError.LoadError;
            }
            if (kind == 2) {
                return ShittyError.Abracabra;
            }
            if (kind == 3) {
                return ErrorSet.ElseError;
            }
            return 42;
        }

        func classify(e: ExtendedError) -> i32 {
            switch (e) {
                case AppError.LoadError {
                    return 10;
                }
                case ShittyError.Abracabra {
                    return 20;
                }
                case ErrorSet.ElseError {
                    return 30;
                }
                case ExtendedError.ExtraError {
                    return 40;
                }
                default {
                    return 99;
                }
            }
        }

        func handle(kind: i32) -> i32 {
            val res: ErrorSet | i32 = produce(kind);
            switch (res) {
                case ErrorSet as e {
                    val wide: ExtendedError = e;
                    return classify(wide);
                }
                case i32 as n {
                    return n;
                }
            }
            return 0;
        }

        func main() -> i32 {
            val a: ErrorSet = AppError.LoadError;
            val b: ExtendedError = ShittyError.Abracabra;
            mut eqFlags: i32 = 0;
            if (a == AppError.LoadError) { eqFlags += 1; }
            if (AppError.LoadError == a) { eqFlags += 2; }
            if (a != ShittyError.Abracabra) { eqFlags += 4; }
            if (b == ShittyError.Abracabra) { eqFlags += 8; }

            println(
                eqFlags, "|",
                handle(1), ",",
                handle(2), ",",
                handle(3), ",",
                handle(4), ",",
                classify(ExtendedError.ExtraError)
            );
            return 0;
        }
        """;

        AssertExecution(code, "15|10,20,30,42,40", expectedExitCode: 0);
    }

    private static ExecutionResult RunExecutableWithLeakCheck(string exePath, int timeoutMs = 5000)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.Environment["BIFY_LEAK_CHECK"] = "1";

        using var process = Process.Start(startInfo);
        Assert.That(process, Is.Not.Null);
        string stdout = process!.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        bool exited = process.WaitForExit(timeoutMs);
        Assert.That(exited, Is.True, $"Process timed out after {timeoutMs}ms. Stdout: {stdout} Stderr: {stderr}");

        return new ExecutionResult(process.ExitCode, stdout, stderr);
    }
}
