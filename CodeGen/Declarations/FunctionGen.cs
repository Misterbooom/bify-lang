#nullable enable
using System;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Core.Validators;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Declarations;

public class FunctionGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    private readonly FunctionBodyEmitter _bodyEmitter = new(ctx);

    public LLVMValueRef DeclareFunction(AstFunctionDecl functionDecl)
    {
        string functionName = functionDecl.FunctionNameNode.Name;
        var mangledName = NameMangler.GenerateFunctionName(_ctx.ModuleContext.Name, functionName);

        var existingFn = _ctx.Module.GetNamedFunction(mangledName);
        if (existingFn.Handle != 0)
        {
            return existingFn;
        }

        if (!FlagChecker.ParseFunctionFlags(functionDecl.FlagNode, out var accessLevel, out var isUnsafe,
                out var isExtern,
                out var error))
        {
            _ctx.Error(error, DiagnosticKind.TYPE, functionDecl.FlagNode);
        }

        if (functionDecl.BlockNode != null && isExtern)
        {
            _ctx.Error("extern function cant have body", DiagnosticKind.SYNTAX, functionDecl.FunctionNameNode);
        }
        else if (functionDecl.BlockNode == null && !isExtern)
        {
            _ctx.Error("missing function body", DiagnosticKind.SYNTAX, functionDecl.FunctionNameNode);
        }

        var returnType = TypeResolver.Resolve(functionDecl.TypeNode, _ctx);
        var parameters = ParameterResolver.Resolve(functionDecl.ArgumentsNode, _ctx);
        var paramTypes = parameters.Select(p => p.Type.Type).ToArray();
        VisibilityChecker.CheckFunctionSignature(_ctx, accessLevel, returnType, parameters, functionDecl);


        var functionType = LLVMTypeRef.CreateFunction(returnType.Type, paramTypes, false);
        LLVMValueRef functionValue;
        var callableType =
            new CallableType(functionName, mangledName, [.. parameters], returnType, functionType, isUnsafe | isExtern,
                isExtern);
        if (callableType.IsExtern)
        {

            ( functionValue, callableType ) = _ctx.ShimGenerator.AddFunction(callableType, functionDecl.IsVariadic);
        }
        else
        {
            if (functionDecl.IsVariadic)
            {
                Fail("variadic args only works in extern functions", DiagnosticKind.TYPE, functionDecl.ArgumentsNode);
            }
            functionValue = _ctx.Module.AddFunction(mangledName, functionType);
        }

        _ctx.CurrentScope.Define(functionName, functionValue, callableType, accessLevel: accessLevel);

        return functionValue;
    }


    public void EmitFunctionBody(AstFunctionDecl functionDecl)
    {
        string functionName = functionDecl.FunctionNameNode.Name;
        if (functionDecl.IsPoison || !_ctx.CurrentScope.TryLookup(functionName, out var sym) || sym.IsPoison)
            return;

        if (sym.Type is not CallableType callableType)
            throw new InvalidOperationException($"Expected CallableType for function '{functionName}'.");

        _ = new FunctionPathChecker(functionDecl, _ctx);

        if (callableType.IsExtern) return;
        var functionValue = _ctx.Module.GetNamedFunction(callableType.FullName);
        if (functionValue.Handle == 0)
            throw new InvalidOperationException("Can't find function in module.");
        _bodyEmitter.Emit(functionValue, callableType, functionDecl.BlockNode);
    }

    public void EmitFunction(AstFunctionDecl functionDecl)
    {
        if (functionDecl.IsPoison)
            return;

        EmitFunctionBody(functionDecl);
    }
}
