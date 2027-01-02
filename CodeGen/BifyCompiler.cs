using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen;

[Flags]
public enum CompilerFlags
{
    NONE = 0,
    EXECUTE = 1 << 0,
    EMIT_AST = 1 << 1,
    EMIT_AST_JSON = 1 << 2,
    EMIT_TOKENS = 1 << 3,
    EMIT_TOKENS_JSON = 1 << 4
}

public sealed record ClangOptions(
    string OptLevel = "2",
    IReadOnlyList<string>? LibraryDirs = null,
    IReadOnlyList<string>? Sanitizers = null,
    IReadOnlyList<string>? ExtraArgs = null);

public class BifyCompiler
{
    static BifyCompiler()
    {
        LLVM.InitializeAllTargetInfos();
        LLVM.InitializeAllTargets();
        LLVM.InitializeAllTargetMCs();
        LLVM.InitializeAllAsmParsers();
        LLVM.InitializeAllAsmPrinters();
    }

    public static unsafe bool VerifyModule(LLVMModuleRef module, out string? error)
    {
        error = null;
        sbyte* message = null;

        if (LLVM.VerifyModule(module, LLVMVerifierFailureAction.LLVMReturnStatusAction, &message) == 0)
            return true;

        if (message != null)
        {
            error = new string(message);
            LLVM.DisposeMessage(message);
        }

        return false;
    }

    public void Compile(
        AstModule moduleNode,
        string outputFilePath,
        CompilerFlags flags,
        DiagnosticBag? initialDiagnostics = null,
        IReadOnlyList<string>? extraObjectFiles = null,
        ClangOptions? clangOptions = null)
    {
        using var ctx = new CodeGenContext(initialDiagnostics);
        string? shimSourcePath = null;
        string? shimObjectPath = null;
        try
        {
            var module = ctx.GenerateModule(moduleNode);
            if (ctx.Diagnostics.HasErrors)
            {
                ErrorFormatter.PrintDiagnostics(ctx.Diagnostics);
                return;
            }

            EmitEntryPoint(ctx, module);

            if (!VerifyModule(module, out var error))
            {
                Console.Error.WriteLine($"LLVM module verification failed:\n{error}");
                if (Path.GetExtension(outputFilePath) == ".ir")
                {
                    File.WriteAllText(outputFilePath, module.ToString());
                }
                Console.Error.WriteLine(module.ToString());
                BifyDebug.LogError(error);
                throw new InvalidOperationException("Module verification failed.");
            }

            OptimizeModule(module, clangOptions?.OptLevel ?? "2");

            shimSourcePath = ctx.ShimGenerator.Generate();
            if (shimSourcePath != null)
                shimObjectPath = CompileShimToObject(shimSourcePath, clangOptions);

            IReadOnlyList<string?>? allExtraObjectFiles = shimObjectPath != null
                ? [.. extraObjectFiles ?? [], shimObjectPath]
                : extraObjectFiles;

            EmitOutput(outputFilePath, flags, module, allExtraObjectFiles, clangOptions);
        }
        catch (BifyCompilationException)
        {
            ErrorFormatter.PrintDiagnostics(ctx.Diagnostics);
        }
        catch (Exception)
        {
            if (ctx.Diagnostics.HasErrors)
                ErrorFormatter.PrintDiagnostics(ctx.Diagnostics);
            throw;
        }
        finally
        {
            if (shimSourcePath != null) File.Delete(shimSourcePath);
            if (shimObjectPath != null) File.Delete(shimObjectPath);
        }
    }

    public static void EmitEntryPoint(CodeGenContext ctx, LLVMModuleRef module)
    {
        LLVMValueRef userMain = FindUserMain(ctx, module);
        if (userMain.Name == "main")
            userMain.Name = "__bify_user_main";

        EmitEntryPointWrapper(ctx, module, userMain);
    }

    private static LLVMValueRef FindUserMain(CodeGenContext ctx, LLVMModuleRef module)
    {
        LLVMValueRef userMain = default;

        for (var fn = module.FirstFunction; fn.Handle != IntPtr.Zero; fn = fn.NextFunction)
        {
            var parts = fn.Name.Split('.');
            if (fn.Name != "main" && (parts.Length != 2 || parts[1] != "main"))
                continue;

            if (userMain.Handle != IntPtr.Zero)
                ctx.Fail($"duplicate 'main' function '{fn.Name}'", DiagnosticKind.NAME);

            userMain = fn;
        }

        if (userMain.Handle == IntPtr.Zero)
            ctx.Fail("missing 'main' function", DiagnosticKind.NAME);

        return userMain;
    }

    private static unsafe void EmitEntryPointWrapper(CodeGenContext ctx, LLVMModuleRef module, LLVMValueRef userMain)
    {
        LLVMTypeRef intType = BifyType.CreateI32(ctx).Type;
        LLVMTypeRef userFnType = LLVM.GlobalGetValueType(userMain);
        LLVMValueRef mainWrapper = module.AddFunction("main", LLVMTypeRef.CreateFunction(intType, [], IsVarArg: false));

        ctx.Builder.PositionAtEnd(mainWrapper.AppendBasicBlock("entry"));
        ctx.StaticLifeCycle.EmitCallInitStatics();

        bool returnsInt = userFnType.ReturnType == intType;
        LLVMValueRef exitCode = ctx.Builder.BuildCall2(userFnType, userMain, Array.Empty<LLVMValueRef>(), returnsInt ? "exit_code" : "");
        ctx.StaticLifeCycle.EmitCallCleanUpStatics();
        ctx.Builder.BuildRet(returnsInt ? exitCode : LLVMValueRef.CreateConstInt(intType, 0, SignExtend: false));
    }

    private void EmitOutput(string outputFilePath, CompilerFlags flags, LLVMModuleRef module, IReadOnlyList<string?>? extraObjectFiles = null, ClangOptions? clangOptions = null)
    {
        string fileExtension = Path.GetExtension(outputFilePath);
        switch (fileExtension)
        {
            case ".o":
                GenerateObjectFile(outputFilePath, module, clangOptions);
                break;
            case ".out" or "":
                GenerateExecutable(outputFilePath, flags, module, extraObjectFiles, clangOptions);
                break;
            case ".ir":
                File.WriteAllText(outputFilePath, module.ToString());
                break;
            default:
                throw new ArgumentException($"Invalid output file extension: '{fileExtension}'");
        }
    }

    public static unsafe void OptimizeModule(LLVMModuleRef module, string optLevel)
    {
        string normalized = NormalizeOptLevel(optLevel);
        if (normalized == "0")
            return;

        string pipeline = $"default<O{normalized}>";
        LLVMTargetMachineRef targetMachine = CreateTargetMachine(normalized);
        var passOptions = LLVM.CreatePassBuilderOptions();
        try
        {
            fixed (byte* pipelinePtr = Encoding.UTF8.GetBytes(pipeline + "\0"))
            {
                var err = LLVM.RunPasses(module, (sbyte*)pipelinePtr, targetMachine, passOptions);
                if (err != null)
                {
                    sbyte* errMsg = LLVM.GetErrorMessage(err);
                    string message = errMsg != null ? new string(errMsg) : "unknown pass error";
                    if (errMsg != null) LLVM.DisposeErrorMessage(errMsg);
                    throw new InvalidOperationException($"LLVM optimization pipeline '{pipeline}' failed: {message}");
                }
            }
        }
        finally
        {
            LLVM.DisposePassBuilderOptions(passOptions);
            LLVM.DisposeTargetMachine(targetMachine);
        }
    }

    public unsafe void GenerateObjectFile(string outputFilePath, LLVMModuleRef module, ClangOptions? clangOptions = null)
    {
        LLVMTargetMachineRef targetMachine = CreateTargetMachine(clangOptions?.OptLevel ?? "2");
        try
        {
            targetMachine.EmitToFile(module, outputFilePath, LLVMCodeGenFileType.LLVMObjectFile);
        }
        finally
        {
            LLVM.DisposeTargetMachine(targetMachine);
        }
    }

    public void GenerateExecutable(string outputFilePath, CompilerFlags flags, LLVMModuleRef module, IReadOnlyList<string?>? extraObjectFiles = null, ClangOptions? clangOptions = null)
    {
        string tempObjFile = Path.Combine(Path.GetTempPath(), $"bify_{Guid.NewGuid():N}.o");
        try
        {
            GenerateObjectFile(tempObjFile, module, clangOptions);
            LinkLibraries(tempObjFile, outputFilePath, extraObjectFiles, clangOptions);
        }
        finally
        {
            File.Delete(tempObjFile);
        }

        if (flags.HasFlag(CompilerFlags.EXECUTE))
            RunProcess(Path.GetFullPath(outputFilePath), []);
    }

    private static string CompileShimToObject(string shimSourcePath, ClangOptions? clangOptions = null)
    {
        string shimObjPath = Path.Combine(Path.GetTempPath(), $"bify_shim_{Guid.NewGuid():N}.o");
        List<string> args = ["-x", "c", "-c", .. CreateCommonClangArgs(clangOptions), shimSourcePath, "-o", shimObjPath];

        try
        {
            RunProcess("clang", args, "Clang shim compilation failed");
            return shimObjPath;
        }
        catch
        {
            File.Delete(shimObjPath);
            throw;
        }
    }

    public void LinkLibraries(string objectFilePath, string outputFilePath, IReadOnlyList<string?>? extraObjectFiles = null, ClangOptions? clangOptions = null)
    {
        List<string> args = CreateCommonClangArgs(clangOptions);

        if (clangOptions?.LibraryDirs != null)
        {
            foreach (string dir in clangOptions.LibraryDirs.Where(d => !string.IsNullOrWhiteSpace(d)))
                args.Add(dir.StartsWith("-L") ? dir : $"-L{dir}");
        }

        args.Add(objectFilePath);
        args.Add(ResolveRuntimePath());

        if (extraObjectFiles != null)
        {
            foreach (string? extraObj in extraObjectFiles)
            {
                if (string.IsNullOrEmpty(extraObj)) continue;

                if (File.Exists(extraObj) || extraObj.StartsWith("-l"))
                    args.Add(extraObj);
                else if (!extraObj.Contains('/') && !extraObj.Contains('\\') &&
                         !extraObj.EndsWith(".o") && !extraObj.EndsWith(".a") && !extraObj.EndsWith(".so"))
                    args.Add($"-l{extraObj}");
                else
                    throw new FileNotFoundException($"Could not find object file to link at '{extraObj}'.", extraObj);
            }
        }

        args.Add("-lm");
        if (clangOptions?.ExtraArgs != null)
            args.AddRange(clangOptions.ExtraArgs.Where(a => !string.IsNullOrWhiteSpace(a)));

        args.Add("-o");
        args.Add(outputFilePath);

        RunProcess("clang", args, "Clang linking failed");
        Console.WriteLine("Successfully compiled.");
    }

    private static List<string> CreateCommonClangArgs(ClangOptions? clangOptions)
    {
        List<string> args = [$"-O{NormalizeOptLevel(clangOptions?.OptLevel)}"];

        if (clangOptions?.Sanitizers is { Count: > 0 })
        {
            var normalized = clangOptions.Sanitizers
                .SelectMany(raw => raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(part => part.ToLowerInvariant() switch
                {
                    "asan" => "address",
                    "ubsan" => "undefined",
                    "lsan" => "leak",
                    "tsan" => "thread",
                    _ => part
                })
                .ToList();

            if (normalized.Count > 0)
                args.Add($"-fsanitize={string.Join(",", normalized)}");
        }

        return args;
    }

    private static void RunProcess(string fileName, IEnumerable<string> args, string? errorContext = null)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardError = errorContext != null,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in args)
            processInfo.ArgumentList.Add(arg);

        using var process = Process.Start(processInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{fileName}'.");

        string error = errorContext != null ? process.StandardError.ReadToEnd() : "";
        process.WaitForExit();

        if (errorContext != null && process.ExitCode != 0)
            throw new InvalidOperationException($"{errorContext}:\n{error}");
    }

    private static string ResolveRuntimePath()
    {
        string? envPath = Environment.GetEnvironmentVariable("BIFY_RUNTIME_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "runtime.o");
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Could not find compiled runtime at '{Path.Combine(AppContext.BaseDirectory, "runtime.o")}'.");
    }

    internal static string NormalizeOptLevel(string? optLevel)
    {
        if (string.IsNullOrWhiteSpace(optLevel))
            return "2";

        string trimmed = optLevel.Trim();
        if (trimmed.StartsWith("-O", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[2..];
        else if (trimmed.StartsWith("O", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[1..];

        trimmed = trimmed.ToLowerInvariant();
        return trimmed is "0" or "1" or "2" or "3" or "s" or "z"
            ? trimmed
            : throw new ArgumentException($"Unsupported optimization level '{optLevel}'. Expected 0, 1, 2, 3, s, or z.");
    }

    internal static unsafe LLVMTargetMachineRef CreateTargetMachine(string optLevel = "2")
    {
        sbyte* targetTriple = LLVM.GetDefaultTargetTriple();
        try
        {
            LLVMTarget* target;
            sbyte* error = null;

            if (LLVM.GetTargetFromTriple(targetTriple, &target, &error) != 0)
            {
                string message = new string(error);
                LLVM.DisposeMessage(error);
                throw new InvalidOperationException($"Error selecting target: {message}");
            }

            LLVMCodeGenOptLevel llvmOptLevel = NormalizeOptLevel(optLevel) switch
            {
                "0" => LLVMCodeGenOptLevel.LLVMCodeGenLevelNone,
                "1" => LLVMCodeGenOptLevel.LLVMCodeGenLevelLess,
                "3" => LLVMCodeGenOptLevel.LLVMCodeGenLevelAggressive,
                _ => LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault
            };

            fixed (byte* cpuPtr = "generic\0"u8)
            fixed (byte* featuresPtr = "\0"u8)
            {
                return LLVM.CreateTargetMachine(
                    target,
                    targetTriple,
                    (sbyte*)cpuPtr,
                    (sbyte*)featuresPtr,
                    llvmOptLevel,
                    LLVMRelocMode.LLVMRelocPIC,
                    LLVMCodeModel.LLVMCodeModelDefault);
            }
        }
        finally
        {
            LLVM.DisposeMessage(targetTriple);
        }
    }
}
