#nullable enable
using System;
using System.Collections.Generic;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Runtime;

public class RuntimePanic(CodeGenContext ctx)
{
    private readonly CodeGenContext _ctx = ctx;
    private readonly Dictionary<string, LLVMValueRef> _messageGlobals = new();
    private (LLVMTypeRef funcType, LLVMValueRef funcValue) _panic;
    private LLVMValueRef _currentLineGlobal;

    private LLVMTypeRef VoidPtrType => LLVMTypeRef.CreatePointer(_ctx.Context.Int8Type, 0);

    public void DefineRuntimeFunctions()
    {
        LLVMTypeRef[] paramTypes = [VoidPtrType, _ctx.Context.Int32Type];
        var funcType = LLVMTypeRef.CreateFunction(_ctx.Context.VoidType, paramTypes);
        var funcVal = _ctx.Module.AddFunction("__bify_panic", funcType);
        _panic = (funcType, funcVal);

        _currentLineGlobal = _ctx.Module.AddGlobal(_ctx.Context.Int32Type, "__bify_current_line");
        _currentLineGlobal.Linkage = LLVMLinkage.LLVMExternalLinkage;
    }

    public void EmitSetCurrentLine(int line)
    {
        if (line <= 0 || _currentLineGlobal.Handle == IntPtr.Zero)
            return;

        var currentBlock = _ctx.Builder.InsertBlock;
        if (currentBlock.Handle == IntPtr.Zero || currentBlock.Terminator.Handle != IntPtr.Zero)
            return;

        var lineVal = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, unchecked((ulong)(uint)line), true);
        _ctx.Builder.BuildStore(lineVal, _currentLineGlobal);
    }

    public void EmitPanic(string message, int line)
    {
        var msgPtr = GetOrCreateMessageGlobal(message);
        var lineVal = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, unchecked((ulong)(uint)line), true);
        _ctx.Builder.BuildCall2(_panic.funcType, _panic.funcValue, [msgPtr, lineVal]);
        _ctx.Builder.BuildUnreachable();
    }

    public void EmitPanicIf(
        LLVMValueRef condition,
        string message,
        AstNode? node,
        string panicBlockName,
        string okBlockName)
    {
        var currentBlock = _ctx.Builder.InsertBlock;
        if (currentBlock.Handle == IntPtr.Zero || currentBlock.Terminator.Handle != IntPtr.Zero)
            return;

        int line = node?.LineNumber is > 0 ? node.LineNumber : _ctx.CurrentLine;
        var fn = currentBlock.Parent;
        var panicBlock = fn.AppendBasicBlock(panicBlockName);
        var okBlock = fn.AppendBasicBlock(okBlockName);

        _ctx.Builder.BuildCondBr(condition, panicBlock, okBlock);

        _ctx.Builder.PositionAtEnd(panicBlock);
        EmitPanic(message, line);

        _ctx.Builder.PositionAtEnd(okBlock);
    }

    public void EmitDivByZeroCheck(LLVMValueRef divisor, BifyType type, AstNode? node = null)
    {
        LLVMValueRef isZero;
        if (type.IsInteger)
        {
            var zero = LLVMValueRef.CreateConstInt(type.Type, 0, type.IsSignedInteger);
            isZero = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, divisor, zero, "is_zero");
        }
        else if (type.Name is "float" or "double")
        {
            var zero = LLVMValueRef.CreateConstReal(type.Type, 0.0);
            isZero = _ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOEQ, divisor, zero, "is_zero");
        }
        else
        {
            return;
        }

        EmitPanicIf(isZero, "division by zero", node, "panic.div_zero", "div.ok");
    }

    public LLVMValueRef EmitNullCheck(LLVMValueRef objPtr, AstNode? node = null)
    {
        var nullPtr = LLVMValueRef.CreateConstPointerNull(objPtr.TypeOf);
        var isNull = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, objPtr, nullPtr, "is_null");
        EmitPanicIf(isNull,  "null pointer dereference", node, "panic.null_ref", "not_null");
        return isNull;
    }

    private LLVMValueRef GetOrCreateMessageGlobal(string message)
    {
        if (_messageGlobals.TryGetValue(message, out var existing))
            return existing;

        var constStr = _ctx.Context.GetConstString(message.AsSpan(), false);
        var globalVar = _ctx.Module.AddGlobal(constStr.TypeOf, ".panic_msg");
        globalVar.Initializer = constStr;
        unsafe
        {
            LLVM.SetGlobalConstant(globalVar, 1);
        }
        globalVar.Linkage = LLVMLinkage.LLVMPrivateLinkage;
        _messageGlobals[message] = globalVar;
        return globalVar;
    }
}
