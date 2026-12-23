#nullable enable
using System;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Core.Validators;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Statements;

public class VariableDeclGen(CodeGenContext ctx) : CodeGenBase(ctx)
{

    public void EmitVariableDecl(AstVarDecl varDecl)
    {
        string varName = varDecl.AssignmentNode.Left.Token.Value;
        if (varDecl.IsPoison || varDecl.AssignmentNode.Right is AstPoison)
        {
            _ctx.CurrentScope.DefinePoison(varName, BifyType.CreateI32(_ctx));
            return;
        }
        try
        {
            using (_ctx.HeapControl.BeginTempScope())
            {
                if (!FlagChecker.CheckVariableFlags(varDecl.Flag?.Flags?.Select(i => i.Token.Value) ?? [], out var error))
                {
                    Fail(error ?? "invalid variable flags", DiagnosticKind.SYNTAX, varDecl);
                }

                if (varDecl.AssignmentNode.Right is AstNew && varDecl.Flag?.HasFlag("weak") == true)
                {
                    Fail("cannot use 'weak' with 'new'", DiagnosticKind.TYPE, varDecl);
                }

                var (varType, initialValue) = ResolveVariableType(_ctx, varDecl);


                bool isWeak = varDecl.Flag?.HasFlag("weak") == true;
                if (isWeak && !varType.IsReference)
                {
                    Fail("'weak' requires reference type", DiagnosticKind.TYPE, varDecl);
                }

                bool isConst = varDecl.Flag?.Token.Value == "val";
                LLVMValueRef alloca = _ctx.BuildEntryAlloca(varType.Type, varName);


                StoreInitialValue(alloca, varType, initialValue, isWeak, varDecl);
                _ctx.CurrentScope.Define(varName, alloca, varType, isConst, isWeak);
            }
        }
        catch (BifyCompilationException)
        {
            _ctx.CurrentScope.DefinePoison(varName, BifyType.CreateI32(_ctx));
            throw;
        }
    }

    public static (BifyType VarType, TypedValue? InitialValue) ResolveVariableType(CodeGenContext ctx, AstVarDecl varDecl)
    {
        var expressionDispatcher = new ExpressionDispatcher(ctx);
        if (varDecl.Type is AstIdentifier id && id.Name == "void")
        {
            if (varDecl.AssignmentNode.Right == null)
                ctx.Fail("inferred variable requires initializer", DiagnosticKind.TYPE, varDecl);

            var init = expressionDispatcher.EmitExpression(varDecl.AssignmentNode.Right! );
            if (init.Type.Name == "void")
                ctx.Fail("variable cannot have type 'void'", DiagnosticKind.TYPE, varDecl);

            BifyDebug.Log($"Intial value: {init}");
            return (init.Type, init);
        }

        var varType = TypeResolver.Resolve(varDecl.Type, ctx);
        TypedValue? initialValue = null;
        if (varDecl.AssignmentNode.Right != null)
        {
            var raw = expressionDispatcher.EmitExpression(varDecl.AssignmentNode.Right, varType);
            initialValue = TypeCaster.ImplicitCast(ctx, raw, varType);
            BifyDebug.Log($"Intial value: {initialValue}");
        }
        return (varType, initialValue);
    }

    private void StoreInitialValue(LLVMValueRef alloca, BifyType varType, TypedValue? initialValue, bool isWeak, AstNode fallbackNode)
    {

        if (initialValue.HasValue)
        {
            var init = initialValue.Value;

            if (varType.IsReference)
            {
                _ctx.HeapControl.BuildArcStoreInit(alloca, init, isWeak);
            }
            else if (varType is UnionType unionType)
            {
                unionType.Init(_ctx, alloca, init, fallbackNode);
            }
            else
            {
                _ctx.Builder.BuildStore(init.Value, alloca);
            }
        }
        else if (varType.IsReference || varType is StructType)
        {
            _ctx.Builder.BuildStore(LLVMValueRef.CreateConstNull(varType.Type), alloca);
        }
        else if (varType is UnionType unionType)
        {
            _ctx.Fail("union type variables must be initialized", DiagnosticKind.TYPE, fallbackNode);
        }
    }

    private unsafe LLVMValueRef FindStoredValue(LLVMValueRef alloca)
    {

        LLVMUseRef use = alloca.FirstUse;

        while (use != default)
        {
            LLVMValueRef user = LLVM.GetUser(use);

            if (user.InstructionOpcode == LLVMOpcode.LLVMStore)
            {
                LLVMValueRef destPtr = user.GetOperand(1);

                if (destPtr == alloca)
                {
                    return user.GetOperand(0);
                }
            }
            use = LLVM.GetNextUse(use);
        }

        throw new InvalidOperationException("Cant find use of alloca");
    }
}
