#nullable enable
using System.Collections.Generic;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Core.Emitters;

public static class ArgumentResolver
{
    public static ArgumentInfo?[] Resolve(
        CodeGenContext ctx,
        AstNode[] argNodes,
        IReadOnlyList<ParameterInfo> parameters,
        AstNode callSite,
        string targetLabel,
        bool isVarArg = false, bool isStructReturn = false, bool isExtern = false)
    {
        IReadOnlyList<ParameterInfo> effectiveParameters = isStructReturn && parameters.Count > 0
            ? parameters.Skip(1).ToArray()
            : parameters;

        ValidateArgCount(
            ctx,
            effectiveParameters.Count,
            argNodes.Length,
            effectiveParameters.Count(i => i.Value != null),
            isVarArg,
            callSite,
            targetLabel);

        var rawArgs = BuildRawArguments(ctx, argNodes, effectiveParameters, isExtern);
        return BindArguments(ctx, rawArgs, effectiveParameters, callSite, isExtern);
    }

    private static void ValidateArgCount(
        CodeGenContext ctx,
        int expected,
        int provided,
        int optionalCount,
        bool isVarArg,
        AstNode callSite,
        string targetLabel)
    {
        int minRequired = expected - optionalCount;
        bool valid = isVarArg
            ? provided >= minRequired
            : provided >= minRequired && provided <= expected;

        if (!valid)
        {
            string expectedText = isVarArg
                ? $"at least {minRequired}"
                : minRequired == expected
                    ? $"{expected}"
                    : $"{minRequired} to {expected}";

            ctx.Fail($"expected {expectedText} argument(s) for {targetLabel.ToLowerInvariant()}, found {provided}",
                DiagnosticKind.TYPE, callSite);
        }
    }

    public static List<(ArgumentInfo Info, AstNode Node)> BuildRawArguments(CodeGenContext ctx, AstNode[] argNodes,
        IEnumerable<ParameterInfo> parameters, bool isExtern)
    {
        var dispatcher = new ExpressionDispatcher(ctx);
        var result = new List<(ArgumentInfo, AstNode)>(argNodes.Length);

        for (int i = 0; i < argNodes.Length; i++)
        {
            AstNode node = argNodes[i];
            if (node is AstNamedArg namedArg)
            {
                var val = EmitValue(ctx, dispatcher, namedArg.Value,
                    parameters.FirstOrDefault(i => i.Name == namedArg.Name.Token.Value)?.Type, isExtern);

                result.Add((new ArgumentInfo(namedArg.Name.Token.Value, val, isPositional: false), node));
                continue;
            }

            var posVal = EmitValue(ctx, dispatcher, node, parameters.ElementAtOrDefault(i)?.Type, isExtern);
            result.Add((new ArgumentInfo(string.Empty, posVal, isPositional: true, Position: i), node));
        }

        return result;
    }

    public static List<ArgumentInfo> GetArguments(CodeGenContext ctx, AstNode[] argNodes)
    {
        List<ArgumentInfo> res = [];
        for (int i = 0; i < argNodes.Length; i++)
        {
            var argNode = argNodes[i];
            var posVal = EmitValue(ctx, new ExpressionDispatcher(ctx), argNode, null, false );

            res.Add(new ArgumentInfo(string.Empty, posVal, isPositional: true, Position: i));
        }

        return res;
    }
    private static ArgumentInfo[] BindArguments(
        CodeGenContext ctx,
        List<(ArgumentInfo Info, AstNode Node)> rawArgs,
        IReadOnlyList<ParameterInfo> parameters,
        AstNode callSite, bool isExtern)
    {
        var bound = new ArgumentInfo?[parameters.Count];
        var varArgs = new List<ArgumentInfo>();
        bool seenNamed = false;

        foreach (var (arg, node) in rawArgs)
        {
            if (arg.isPositional)
            {
                if (seenNamed)
                    ctx.Fail("positional argument after named argument", DiagnosticKind.SYNTAX, node);

                if (arg.Position >= parameters.Count)
                {
                    varArgs.Add(arg);
                    continue;
                }

                bound[arg.Position] = CastArgument(ctx, arg, parameters[arg.Position], node);
                continue;
            }

            seenNamed = true;
            int index = FindParameterIndex(parameters, arg.Name);
            if (index < 0)
                ctx.Fail($"unknown parameter '{arg.Name}'", DiagnosticKind.NAME, node);

            if (bound[index] != null)
                ctx.Fail($"duplicate argument '{arg.Name}'", DiagnosticKind.TYPE, node);

            bound[index] = CastArgument(ctx, arg, parameters[index], node);
        }

        return CollectBoundArguments(ctx, bound, varArgs, parameters, callSite, isExtern);
    }

    private static ArgumentInfo[] CollectBoundArguments(
        CodeGenContext ctx,
        ArgumentInfo?[] bound,
        List<ArgumentInfo> varArgs,
        IReadOnlyList<ParameterInfo> parameters,
        AstNode callSite, bool isExtern)
    {
        var dispatcher = new ExpressionDispatcher(ctx);
        var result = new ArgumentInfo[parameters.Count + varArgs.Count];

        for (int i = 0; i < parameters.Count; i++)
        {
            var arg = bound[i];
            if (arg == null)
            {
                if (parameters[i].Value == null)
                {
                    ctx.Fail($"missing argument '{parameters[i].Name}'", DiagnosticKind.TYPE, callSite);
                    continue;
                }

                var defaultVal = EmitValue(ctx, dispatcher, parameters[i].Value, parameters[i].Type, isExtern);
                var defaultArg = new ArgumentInfo(parameters[i].Name, defaultVal, isPositional: false, Position: i);
                arg = CastArgument(ctx, defaultArg, parameters[i], parameters[i].Value);
            }

            result[i] = arg;
        }

        for (int i = 0; i < varArgs.Count; i++)
            result[parameters.Count + i] = varArgs[i];

        return result;
    }

    private static TypedValue EmitValue(CodeGenContext ctx, ExpressionDispatcher dispatcher, AstNode expr,
        BifyType expectedType, bool isExtern)
    {
        bool expectStructAsPtr = expectedType is PointerType ptrType && ptrType.InnerType is StructType && isExtern;
        if (expectStructAsPtr)
        {
            LValueResolver lValueResolver = new LValueResolver(ctx);
            if (lValueResolver.TryResolveLValue(expr, out var lvalue))
            {
                return new TypedValue(lvalue.Pointer, expectedType);
            }
        }


        var val = dispatcher.EmitExpression(expr, expectedType);
        if (expectStructAsPtr && val.Type is StructType structType)
        {
            var alloc = ctx.BuildEntryAlloca(structType.LlvmStructType, "extern_struct_tmp");
            ctx.Builder.BuildStore(val.Value, alloc);
            return new TypedValue(alloc, BifyType.CreatePointer(structType, ctx));
        }

        return val;
    }

    private static ArgumentInfo CastArgument(CodeGenContext ctx, ArgumentInfo arg, ParameterInfo param, AstNode node)
    {
        if (!TypeCaster.CanImplicitCast(arg.Value.Type, param.Type))
            ctx.Fail($"expected type '{param.Type.Name}' for '{param.Name}', found '{arg.Value.Type.Name}'",
                DiagnosticKind.TYPE, node);

        var castVal = TypeCaster.ImplicitCast(ctx, arg.Value, param.Type);
        if (param.Type is UnionType unionType)
        {
            var alloc = ctx.BuildEntryAlloca(unionType.Type, "tempUnion");
            unionType.Init(ctx, alloc, castVal, node);
            castVal = new TypedValue(ctx.Builder.BuildLoad2(unionType.Type, alloc, "loadUn" ), unionType);
            if (unionType.HasArc)
                ctx.HeapControl.TrackTemp(castVal);
        }
        return arg with { Value = castVal };
    }

    private static int FindParameterIndex(IReadOnlyList<ParameterInfo> parameters, string name)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].Name == name)
                return i;
        }

        return -1;
    }
}
