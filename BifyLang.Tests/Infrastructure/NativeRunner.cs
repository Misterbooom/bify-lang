#nullable enable
using System.Diagnostics;
using BifyLang.CodeGen;

namespace BifyLang.Tests.Infrastructure;

public record ExecutionResult(int ExitCode, string Stdout, string Stderr);

public static class NativeRunner
{
    public static ExecutionResult Run(string code, int timeoutMs = 5000, bool leakCheck = true)
    {
        string tempExe = Path.Combine(Path.GetTempPath(), $"bify_test_{Guid.NewGuid():N}.out");
        try
        {
            var compiler = new BifyCompiler();
            using var compiled = Bify.Compile(code);
            if (!compiled.Context.Diagnostics.HasErrors)
                BifyCompiler.EmitEntryPoint(compiled.Context, compiled.Module);
            compiled.AssertValid();

            compiler.GenerateExecutable(tempExe, CompilerFlags.NONE, compiled.Module);

            if (!File.Exists(tempExe))
            {
                Assert.Fail($"Compiler did not produce output executable at {tempExe}");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = tempExe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (leakCheck)
                startInfo.Environment["BIFY_LEAK_CHECK"] = "1";
            else
                startInfo.Environment.Remove("BIFY_LEAK_CHECK");

            using var process = new Process { StartInfo = startInfo };
            process.Start();

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(); } catch { }
                Assert.Fail($"Process timed out after {timeoutMs}ms.\nStdout so far: {stdout}\nStderr: {stderr}");
            }

            return new ExecutionResult(process.ExitCode, stdout, stderr);
        }
        finally
        {
            if (File.Exists(tempExe))
            {
                try { File.Delete(tempExe); } catch { }
            }
        }
    }
}
