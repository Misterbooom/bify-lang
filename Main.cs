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
    static Task<int> Main(string[] args)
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
        var linkOption = new Option<FileInfo[]>("link", aliases: ["--link", "-l"])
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

        rootCommand.SetAction(result =>
        {
            FileInfo? input = result.GetValue(inputArgument);
            if (input == null)
            {
                Console.WriteLine("No input file specified. Provide a file path to compile.");
                return;
            }

            FileInfo? output = result.GetValue(outputOption);
            bool exec = result.GetValue(execOption);
            bool emitAst = result.GetValue(emitAstOption);
            bool emitAstJson = result.GetValue(emitAstJsonOption);
            bool emitTokens = result.GetValue(emitTokensOption);
            bool emitTokensJson = result.GetValue(emitTokensJsonOption);
            FileInfo[]? linkFiles = result.GetValue(linkOption);

            var compilerFlags = CompilerFlags.NONE;
            if (exec) compilerFlags |= CompilerFlags.EXECUTE;
            if (emitAst) compilerFlags |= CompilerFlags.EMIT_AST;
            if (emitAstJson) compilerFlags |= CompilerFlags.EMIT_AST_JSON;
            if (emitTokens) compilerFlags |= CompilerFlags.EMIT_TOKENS;
            if (emitTokensJson) compilerFlags |= CompilerFlags.EMIT_TOKENS_JSON;

            string[]? extraObjectFiles = linkFiles is { Length: > 0 }
                ? linkFiles.Select(f => f.FullName).ToArray()
                : null;

            CompilationHelper.CompileFile(input.FullName, output?.FullName, compilerFlags, extraObjectFiles);
        });

        return Task.FromResult(rootCommand.Parse(args).Invoke());
    }
}
