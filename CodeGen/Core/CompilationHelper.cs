using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BifyLang.Ast;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using BifyLang.Parser;

namespace BifyLang.CodeGen.Core;

public static class CompilationHelper
{
    public static List<Token> Tokenize(string filePath, DiagnosticBag? diagnostics = null)
    {
        DiagnosticBag bag = diagnostics ?? new DiagnosticBag();
        BifyDebug.SetLogFile("bify.log");
        string code = File.ReadAllText(filePath);

        Stopwatch stopwatch = Stopwatch.StartNew();
        MyLexer lexer = new(code, bag, filePath);
        List<Token> tokens = lexer.Tokenize();
        stopwatch.Stop();
        BifyDebug.Log($"Tokenization completed in {stopwatch.ElapsedMilliseconds} ms.{Environment.NewLine}{tokens.TokensToString()}");

        return tokens;
    }

    public static AstModule ParseToAst(string filePath, DiagnosticBag? diagnostics = null)
    {
        DiagnosticBag bag = diagnostics ?? new DiagnosticBag();
        List<Token> tokens = Tokenize(filePath, bag);
        string[] codeByLine = File.ReadAllText(filePath).Split('\n');

        Stopwatch stopwatch = Stopwatch.StartNew();
        AstTree astParser = new(codeByLine, bag, filePath);
        AstNode node = astParser.ParseTokens(tokens);
        stopwatch.Stop();
        BifyDebug.Log($"AST parsing completed in {stopwatch.ElapsedMilliseconds} ms.{Environment.NewLine}{node}");

        return (AstModule)node;
    }

    public static void CompileFile(
        string filePath,
        string? outputFilePath = null,
        CompilerFlags flags = CompilerFlags.NONE,
        IReadOnlyList<string>? extraObjectFiles = null,
        ClangOptions? clangOptions = null)
    {
        bool emitTokensJson = flags.HasFlag(CompilerFlags.EMIT_TOKENS_JSON);
        bool emitTokens = flags.HasFlag(CompilerFlags.EMIT_TOKENS);
        bool emitAstJson = flags.HasFlag(CompilerFlags.EMIT_AST_JSON);
        bool emitAst = flags.HasFlag(CompilerFlags.EMIT_AST);
        string resolvedOutPath = outputFilePath ?? Path.ChangeExtension(filePath, ".out");

        if (!emitAstJson && !emitTokensJson)
            Console.WriteLine($"Compiling {resolvedOutPath}");

        DiagnosticBag diagnostics = new();

        if (emitTokensJson || emitTokens)
        {
            List<Token> tokens = Tokenize(filePath, diagnostics);
            string tokOutput = emitTokensJson ? tokens.TokensToJson() : tokens.TokensToString();
            if (!string.IsNullOrWhiteSpace(outputFilePath))
                File.WriteAllText(outputFilePath, tokOutput);
            else
                Console.WriteLine(tokOutput);

            if (!emitAstJson && !emitAst && !flags.HasFlag(CompilerFlags.EXECUTE))
                return;
        }

        AstModule astModule = ParseToAst(filePath, diagnostics);

        if (emitAstJson || emitAst)
        {
            string astOutput = emitAstJson ? astModule.ToJson() : astModule.ToString();
            if (!string.IsNullOrWhiteSpace(outputFilePath))
                File.WriteAllText(outputFilePath, astOutput);
            else
                Console.WriteLine(astOutput);

            if (!flags.HasFlag(CompilerFlags.EXECUTE))
                return;
        }

        var compiler = new BifyCompiler();
        compiler.Compile(astModule, resolvedOutPath, flags, diagnostics, extraObjectFiles, clangOptions);
    }
}