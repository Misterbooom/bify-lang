using System;
using System.CommandLine;
using System.IO;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using Spectre.Console;

namespace BifyLang;

internal class Program
{
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var rawOut = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Out = new AnsiConsoleOutput(rawOut)
        });

        var inputArgument = new Argument<FileInfo?>("input") { Arity = ArgumentArity.ZeroOrOne };
        var outputOption = new Option<FileInfo?>("--output", "-o");
        var execOption = new Option<bool>("--exec", "-e");
        var emitAstOption = new Option<bool>("--emit-ast");
        var emitAstJsonOption = new Option<bool>("--emit-ast-json");
        var emitTokensOption = new Option<bool>("--emit-tokens");
        var emitTokensJsonOption = new Option<bool>("--emit-tokens-json");
        var linkOption = new Option<string[]>("--link", "-l") { AllowMultipleArgumentsPerToken = true };
        var libDirOption = new Option<string[]>("--lib-dir", "-L") { AllowMultipleArgumentsPerToken = true };
        var optOption = new Option<string>("--opt", "-O") { DefaultValueFactory = _ => "2" };
        var debugOption = new Option<bool>("--debug", "-g");
        var sanitizeOption = new Option<string[]>("--sanitize") { AllowMultipleArgumentsPerToken = true };
        var clangArgOption = new Option<string[]>("--clang-arg", "-C") { AllowMultipleArgumentsPerToken = true };

        var rootCommand = new RootCommand("BifyLang Compiler")
        {
            inputArgument,
            outputOption,
            execOption,
            emitAstOption,
            emitAstJsonOption,
            emitTokensOption,
            emitTokensJsonOption,
            linkOption,
            libDirOption,
            optOption,
            debugOption,
            sanitizeOption,
            clangArgOption
        };

        ParseResult parseResult = rootCommand.Parse(args);
        if (parseResult.Action is not null || parseResult.Errors.Count > 0)
            return parseResult.Invoke();

        FileInfo? input = parseResult.GetValue(inputArgument);
        if (input == null)
        {
            Console.WriteLine("No input file specified. Provide a file path to compile.");
            return 0;
        }

        CompilerFlags compilerFlags =
            (parseResult.GetValue(execOption) ? CompilerFlags.EXECUTE : 0) |
            (parseResult.GetValue(emitAstOption) ? CompilerFlags.EMIT_AST : 0) |
            (parseResult.GetValue(emitAstJsonOption) ? CompilerFlags.EMIT_AST_JSON : 0) |
            (parseResult.GetValue(emitTokensOption) ? CompilerFlags.EMIT_TOKENS : 0) |
            (parseResult.GetValue(emitTokensJsonOption) ? CompilerFlags.EMIT_TOKENS_JSON : 0);

        var clangOptions = new ClangOptions(
            OptLevel: parseResult.GetValue(optOption) ?? "2",
            DebugSymbols: parseResult.GetValue(debugOption),
            LibraryDirs: parseResult.GetValue(libDirOption),
            Sanitizers: parseResult.GetValue(sanitizeOption),
            ExtraArgs: parseResult.GetValue(clangArgOption));

        CompilationHelper.CompileFile(
            input.FullName,
            parseResult.GetValue(outputOption)?.FullName,
            compilerFlags,
            parseResult.GetValue(linkOption),
            clangOptions);
        return 0;
    }
}
