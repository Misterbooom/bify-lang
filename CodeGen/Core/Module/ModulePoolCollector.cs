using System;
using System.Collections.Generic;
using System.IO;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Core.Module;

public class ModulePoolCollector(CodeGenContext ctx) : CodeGenBase(ctx)
{
    private readonly List<ModuleInfo> _modulePool = [];
    private readonly HashSet<string> _visitedPaths = new(StringComparer.OrdinalIgnoreCase);

    public ModuleInfo[] Collect(AstModule rootModule)
    {
        _modulePool.Clear();
        _visitedPaths.Clear();

        string rootFullPath = Path.GetFullPath(rootModule.ModulePath);
        _visitedPaths.Add(rootFullPath);

        using (_ctx.EnterModule(rootModule.Name, rootFullPath))
        {
            CollectRecursive(rootModule, rootFullPath);
        }

        return [.. _modulePool];
    }

    private void CollectRecursive(AstModule module, string currentFilePath)
    {
        var seenNonImport = false;
        foreach (var child in module.ChildNodes)
        {
            if (child is AstPoison)
                continue;

            _ctx.CurrentLine = child.LineNumber;

            if (child is AstImport importNode)
            {
                if (seenNonImport)
                    Fail("imports must be at top of file", DiagnosticKind.IMPORT, importNode);

                string fullPath = ResolveImportPath(importNode.Path, currentFilePath);
                if (!File.Exists(fullPath))
                    Fail($"module file not found '{fullPath}'", DiagnosticKind.IMPORT, importNode);

                if (!_visitedPaths.Add(fullPath))
                    continue;

                AstModule importedAst = CompilationHelper.ParseToAst(fullPath, _ctx.Diagnostics);

                _modulePool.Add(new ModuleInfo(importedAst.Name, fullPath, importedAst, new ModuleContext(_ctx, importedAst.Name, fullPath)));
                using (_ctx.EnterModule(importedAst.Name, fullPath))
                {
                    CollectRecursive(importedAst, fullPath);
                }
            }
            else
            {
                seenNonImport = true;
            }
        }
    }

    private static string ResolveImportPath(string importPath, string currentFilePath)
    {
        string normalized = importPath;
        if (!normalized.EndsWith(".bify") && !normalized.EndsWith("/"))
            normalized += ".bify";

        string basePath = Path.GetDirectoryName(currentFilePath) ?? "";
        string localPath = string.IsNullOrEmpty(basePath)
            ? Path.GetFullPath(normalized)
            : Path.GetFullPath(Path.Combine(basePath, normalized));

        if (File.Exists(localPath))
            return localPath;

        if (TryResolveStdPath(normalized, out string stdFile))
            return stdFile;

        return localPath;
    }

    private static bool TryResolveStdPath(string normalizedImport, out string stdFile)
    {
        stdFile = string.Empty;
        string? relative = null;
        if (normalizedImport == "std.bify")
        {
            relative = "std.bify";
        }
        else if (normalizedImport.StartsWith("std/") || normalizedImport.StartsWith("std\\"))
        {
            relative = normalizedImport[4..];
        }

        if (relative == null)
            return false;

        string? stdDir = FindStdDirectory();
        if (stdDir == null)
            return false;

        string candidate = Path.GetFullPath(Path.Combine(stdDir, relative));
        if (!File.Exists(candidate))
            return false;

        stdFile = candidate;
        return true;
    }

    private static string? FindStdDirectory()
    {
        string? envDir = Environment.GetEnvironmentVariable("BIFY_STD_PATH");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
            return envDir;

        string cwdStd = Path.Combine(Directory.GetCurrentDirectory(), "std");
        if (Directory.Exists(cwdStd))
            return cwdStd;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "std");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }
}
