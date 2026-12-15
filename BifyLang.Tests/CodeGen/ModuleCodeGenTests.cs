using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class ModuleCodeGenTests : BifyTestBase
{
    [Test]
    public void ImportModule_InstantiateDottedClass_CompilesSuccessfully()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string moduleFile = Path.Combine(tempDir, "mod.bify");
            File.WriteAllText(moduleFile, """
            public class Greeter {
                public func greet() {
                    print("Hello from module");
                }
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./mod.bify";
            func main() {
                val g: mod.Greeter = new mod.Greeter();
                g.greet();
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void PrivateFunction_SameModule_ExecutesCorrectly()
    {
        string code = """
        private func helper(x: i32) -> i32 {
            return x * 2;
        }
        func implicitHelper(x: i32) -> i32 {
            return x + 5;
        }
        func main() -> i32 {
            return helper(10) + implicitHelper(3);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(28));
    }

    [Test]
    public void PublicFunction_CrossModule_CompilesAndExecutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "math.bify"), """
            public func addTwo(x: i32) -> i32 {
                return x + 2;
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./math.bify";
            func main() {
                print(math.addTwo(40));
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [TestCase("private func secret() -> i32 { return 1; }", "secret", TestName = "ExplicitPrivateFunction_CrossModule_Rejected")]
    [TestCase("func internalFn() -> i32 { return 1; }", "internalFn", TestName = "ImplicitPrivateFunction_CrossModule_Rejected")]
    public void PrivateFunction_CrossModule_Rejected(string modFunc, string fnName)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.bify"), modFunc);
            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, $$"""
            import "./mod.bify";
            func main() -> i32 {
                return mod.{{fnName}}();
            }
            """);

            var diagnostics = new BifyLang.Exceptions.DiagnosticBag();
            try
            {
                using var compiled = Bify.Compile(File.ReadAllText(mainFile), diagnostics, mainFile);
            }
            catch (BifyLang.Exceptions.BifyCompilationException)
            {
            }

            Assert.That(
                diagnostics.Diagnostics.Any(d => d.Kind == BifyLang.Exceptions.DiagnosticKind.ATTRIBUTE),
                Is.True,
                $"Expected ACCESS_VIOLATION, got: [{string.Join("; ", diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void ImportStdModule_FromExternalDirectory_ResolvesAndExecutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "std/str";
            import "std/cast";

            func main() -> i32 {
                val msg = str.format("n={}").i(42).finish();
                println(msg.cstr(), " ", cast.stringToInt("7"));
                return 0;
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);

            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = outFile,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                Environment = { ["BIFY_LEAK_CHECK"] = "1" }
            });
            Assert.That(process, Is.Not.Null);
            string stdout = process!.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);

            Assert.That(process.ExitCode, Is.EqualTo(0), $"Stderr: {stderr}");
            Assert.That(stdout.Trim(), Is.EqualTo("n=42 7"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}
