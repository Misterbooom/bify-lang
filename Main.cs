#define DEBUG_COMPILE
using System;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using Spectre.Console;

namespace BifyLang;

internal class Program
{
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var rawOut = new StreamWriter(Console.OpenStandardOutput())
        {
            AutoFlush = true
        };

        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Out = new AnsiConsoleOutput(rawOut)
        });


        var inputArgument = new Argument<FileInfo?>("input") { Arity = ArgumentArity.ZeroOrOne };
        var outputOption = new Option<FileInfo?>("output", aliases: ["--output", "-o"]);
        var execOption = new Option<bool>("exec", aliases: ["--exec", "-e"]);
        var emitAstOption = new Option<bool>("emit-ast", aliases: ["--emit-ast"]);
        var emitAstJsonOption = new Option<bool>("emit-ast-json", aliases: ["--emit-ast-json"]);
        var emitTokensOption = new Option<bool>("emit-tokens", aliases: ["--emit-tokens"]);
        var emitTokensJsonOption = new Option<bool>("emit-tokens-json", aliases: ["--emit-tokens-json"]);
        var linkOption = new Option<string[]>("link", aliases: ["--link", "-l"])
        {
            AllowMultipleArgumentsPerToken = true
        };

        var rootCommand = new RootCommand("BifyLang Compiler")
        {
            inputArgument,
            outputOption,
            execOption,
            emitAstOption,
            emitAstJsonOption,
            emitTokensOption,
            emitTokensJsonOption,
            linkOption
        };

        ParseResult parseResult = rootCommand.Parse(args);
        if (parseResult.Action is not null || parseResult.Errors.Count > 0)
        {
            return parseResult.Invoke();
        }

        FileInfo? input = parseResult.GetValue(inputArgument);
        if (input == null)
        {
            Console.WriteLine("No input file specified. Provide a file path to compile.");
            return 0;
        }

        FileInfo? output = parseResult.GetValue(outputOption);
        bool exec = parseResult.GetValue(execOption);
        bool emitAst = parseResult.GetValue(emitAstOption);
        bool emitAstJson = parseResult.GetValue(emitAstJsonOption);
        bool emitTokens = parseResult.GetValue(emitTokensOption);
        bool emitTokensJson = parseResult.GetValue(emitTokensJsonOption);
        string[]? linkFiles = parseResult.GetValue(linkOption);

        var compilerFlags = CompilerFlags.NONE;
        if (exec) compilerFlags |= CompilerFlags.EXECUTE;
        if (emitAst) compilerFlags |= CompilerFlags.EMIT_AST;
        if (emitAstJson) compilerFlags |= CompilerFlags.EMIT_AST_JSON;
        if (emitTokens) compilerFlags |= CompilerFlags.EMIT_TOKENS;
        if (emitTokensJson) compilerFlags |= CompilerFlags.EMIT_TOKENS_JSON;

        string[]? extraObjectFiles = linkFiles is { Length: > 0 }
            ? linkFiles
            : null;

        CompilationHelper.CompileFile(input.FullName, output?.FullName, compilerFlags, extraObjectFiles);
        return 0;
    }
}
