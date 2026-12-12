#nullable enable
using System.Diagnostics;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
public class ExternLinkTests
{
    [Test]
    public void CompileFile_WithExtraObjectFile_LinksAndExecutesExternFunctions()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string cFile = Path.Combine(tempDir, "helper.c");
            string objFile = Path.Combine(tempDir, "helper.o");
            string bifyFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");

            File.WriteAllText(cFile, """
            #include <stdint.h>

            int32_t ext_add(int32_t a, int32_t b) {
                return a + b;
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
            extern func ext_add(a: i32, b: i32) -> i32;

            func main() -> i32 {
                unsafe {
                    printf("%d\n", ext_add(19, 23));
                }
                return 0;
            }
            """);

            CompilationHelper.CompileFile(bifyFile, outFile, CompilerFlags.NONE, [objFile]);
            Assert.That(File.Exists(outFile), Is.True);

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
            process.WaitForExit(5000);

            Assert.That(process.ExitCode, Is.EqualTo(0), $"Stderr: {stderr}");
            Assert.That(stdout.Trim(), Is.EqualTo("42"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void CompileFile_MissingExtraObjectFile_ThrowsFileNotFound()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string bifyFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");
            string missingObj = Path.Combine(tempDir, "does_not_exist.o");

            File.WriteAllText(bifyFile, "func main() -> i32 { return 0; }");

            Assert.Throws<FileNotFoundException>(() =>
                CompilationHelper.CompileFile(bifyFile, outFile, CompilerFlags.NONE, [missingObj]));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void ShimGenerator_WithoutStructExterns_ReturnsNull()
    {
        using var m = Bify.Compile("""
        extern func ext_ping(x: i32) -> i32;
        func main() {}
        """);
        m.AssertValid();
        Assert.That(m.Context.ShimGenerator.Generate(), Is.Null);
    }

    [Test]
    public void CompileFile_SelfReferentialNestedStructsAndDuplicateCrossModuleExtern_LinksAndExecutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string cFile = Path.Combine(tempDir, "nodes.c");
            string objFile = Path.Combine(tempDir, "nodes.o");
            string typesFile = Path.Combine(tempDir, "types.bify");
            string subFile = Path.Combine(tempDir, "sub.bify");
            string mainFile = Path.Combine(tempDir, "main.bify");
            string outFile = Path.Combine(tempDir, "main.out");

            File.WriteAllText(cFile, """
            #include <stdint.h>

            typedef struct Node Node;
            struct Node {
                int32_t value;
                Node *next;
            };

            typedef struct {
                Node head;
            } Chain;

            int32_t sum_chain(Chain c) {
                int32_t total = c.head.value;
                Node *cur = c.head.next;
                while (cur) {
                    total += cur->value;
                    cur = cur->next;
                }
                return total;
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

            File.WriteAllText(typesFile, """
            public struct Node {
                val value: i32;
                val next: Node*;
            }

            public struct Chain {
                val head: Node;
            }
            """);

            File.WriteAllText(subFile, """
            import "./types.bify";
            extern func sum_chain(c: types.Chain) -> i32;

            public func evalSub(c: types.Chain) -> i32 {
                unsafe {
                    return sum_chain(ref c);
                }
            }
            """);

            File.WriteAllText(mainFile, """
            import "./types.bify";
            import "./sub.bify";
            extern func sum_chain(c: types.Chain) -> i32;

            func main() -> i32 {
                unsafe {
                    val tail = new types.Node(value: 30, next: null);
                    val head = new types.Node(value: 12, next: ref tail);
                    val chain = new types.Chain(head: head);
                    val a = sum_chain(ref chain);
                    val b = sub.evalSub(chain);
                    printf("%d %d\n", a, b);
                }
                return 0;
            }
            """);

            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE, [objFile]);
            Assert.That(File.Exists(outFile), Is.True);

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
            process.WaitForExit(5000);

            Assert.That(process.ExitCode, Is.EqualTo(0), $"Stderr: {stderr}");
            Assert.That(stdout.Trim(), Is.EqualTo("42 42"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}
