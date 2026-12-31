#nullable enable
using System;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Runtime;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Core.Validators;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class CallGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public TypedValue EmitCall(AstCall call)
    {
        if (call.CallableName is AstIdentifier { Name: "base" } or AstMemberAccess { Left: AstIdentifier { Name: "base" } })
            return HandleBaseCall(call);
        if (call.CallableName is AstMemberAccess)
            return HandleMemberCall(call);
        if (call.CallableName is AstIdentifier id)
        {
            if (id.Name is "println" or "print")
                return BuiltinFunctions.HandlePrint(_ctx, call, id.Name);
            if (id.Name == "__bify_get_tag")
                return BuiltinFunctions.HandleGetTag(_ctx, call);
        }
        var target = new ExpressionDispatcher(_ctx).EmitExpression(call.CallableName);
        if (target.Type is not CallableType fn)
            return Fail<TypedValue>($"cannot call '{call.CallableName.Token.Value}'", DiagnosticKind.TYPE, call);

        var args = ResolveArgs(call, fn).ToList();
        var raw = args.Select(a => a.Value.Value).ToList();
        CheckUnsafe(fn, call.CallableName);
        LLVMValueRef alloc = default;
        StructType? retStruct = fn.IsExtern ? fn.ReturnType as StructType : null;

        if (retStruct != null)
        {
            alloc = _ctx.BuildEntryAlloca(retStruct.LlvmStructType, "_struct");
            raw.Insert(0, alloc);
        }

        var res = _ctx.Builder.BuildCall2(fn.Type, target.Value, raw.ToArray());

        if (retStruct != null)
        {
            res = _ctx.Builder.BuildLoad2(retStruct.LlvmStructType, alloc, "load");
        }

        return new TypedValue(res, fn.ReturnType);
    }

    private TypedValue HandleMemberCall(AstCall call)
    {
        if (call.CallableName is not AstMemberAccess access)
            throw new Exception("Target node is not member access");

        if (access.Right is not AstIdentifier id)
            return Fail<TypedValue>("expected member identifier", DiagnosticKind.ATTRIBUTE, call);

        var (thisPtr, type, moduleType) = ResolveReceiver(access.Left, call);
        if (moduleType != null)
            return HandleModuleCall(call, moduleType, id.Name);

        if (!type!.Methods.TryGetValue(id.Name, out var method))
            return Fail<TypedValue>($"no method '{id.Name}' in '{type.Name}'", DiagnosticKind.ATTRIBUTE, call);

        if (method.IsPoison)
            return AbortPoison<TypedValue>();
        if (!method.IsStatic && !thisPtr.HasValue)
        {
            return Fail<TypedValue>($"cannot call instance method '{id.Name}' on static type '{type.Name}'",
                DiagnosticKind.TYPE, call);
        }

        MemberResolver.CheckAccess(_ctx, method.DeclaringType, method.AccessLevel, method.Name, method.IsStatic);

        var args = ResolveArgs(call, method.Signature);

        LLVMValueRef callee;
        LLVMValueRef[] raw;
        if (method.IsStatic && thisPtr.HasValue)
        {
            return Fail<TypedValue>(
                $"cannot call static method '{method.Name} on instance of '{method.DeclaringType.Name}'",
                DiagnosticKind.TYPE, call.CallableName);
        }
        else if (method.IsStatic)
        {
            callee = method.FunctionValue;
            raw = [.. args.Select(a => a.Value.Value)];
        }

        else if (type is ArrayType arrayType)
        {
            callee = method.FunctionValue;
            raw = ArrayHelper.BuildRuntimeArgs(_ctx, arrayType, method.Name, thisPtr!.Value, args, call);
        }
        else
        {
            if (type is ClassType)
                _ctx.RuntimePanic.EmitNullCheck(thisPtr!.Value, call);
            callee = ResolveMethodCallee(ctx, type, thisPtr!.Value, method);
            raw = [thisPtr.Value, .. args.Select(a => a.Value.Value)];
        }

        CheckUnsafe(method.Signature, call.CallableName);
        var res = _ctx.Builder.BuildCall2(method.Signature.Type, callee, raw);
        return new TypedValue(res, method.Signature.ReturnType);
    }

    private TypedValue HandleBaseCall(AstCall call)
    {
        if (_ctx.CurrentCompositeType is not ClassType currentClass)
            return Fail<TypedValue>("cannot use 'base' outside of class", DiagnosticKind.TYPE, call);

        if (currentClass.Parent is not { } parent)
            return Fail<TypedValue>($"class '{currentClass.Name}' has no base class", DiagnosticKind.TYPE, call);

        if (!_ctx.CurrentScope.TryLookup("this", out var thisSym))
            return Fail<TypedValue>("cannot use 'base' in static context", DiagnosticKind.TYPE, call);

        ClassMethod method;
        if (call.CallableName is AstIdentifier)
        {
            if (!_ctx.CurrentScope.IsConstructor)
                return Fail<TypedValue>("base constructor call is only allowed in constructor", DiagnosticKind.TYPE, call);

            if (!_ctx.CurrentScope.AllowBaseCall)
                return Fail<TypedValue>("'base' call must be first statement in constructor", DiagnosticKind.SYNTAX, call);

            _ctx.CurrentScope.AllowBaseCall = false;
            if (!parent.Methods.TryGetValue("constructor", out method))
                return Fail<TypedValue>($"no constructor in '{parent.Name}'", DiagnosticKind.ATTRIBUTE, call);
        }
        else if (call.CallableName is AstMemberAccess access)
        {
            if (access.Right is not AstIdentifier id)
                return Fail<TypedValue>("expected member identifier", DiagnosticKind.ATTRIBUTE, call);

            if (id.Name is "constructor" or DestructorSynthesizer.DestructorName)
                return Fail<TypedValue>($"cannot call '{id.Name}' on 'base'", DiagnosticKind.TYPE, call);

            if (!parent.Methods.TryGetValue(id.Name, out method))
                return Fail<TypedValue>($"no method '{id.Name}' in '{parent.Name}'", DiagnosticKind.ATTRIBUTE, call);
        }
        else
        {
            throw new Exception("Target node is not base call");
        }

        if (method.IsPoison)
            return AbortPoison<TypedValue>();

        if (method.IsStatic)
            return Fail<TypedValue>(
                $"cannot call static method '{method.Name}' on 'base'",
                DiagnosticKind.TYPE, call.CallableName);

        if (method.IsAbstract)
            return Fail<TypedValue>($"cannot call abstract method '{method.Name}'", DiagnosticKind.TYPE, call);

        MemberResolver.CheckAccess(_ctx, method.DeclaringType, method.AccessLevel, method.Name, method.IsStatic);
        CheckUnsafe(method.Signature, call.CallableName);

        var args = ResolveArgs(call, method.Signature);
        var thisPtr = _ctx.Builder.BuildLoad2(thisSym.Type.Type, thisSym.Pointer, "this_ptr");
        var callee = ResolveBaseCallee(parent, method);
        LLVMValueRef[] raw = [thisPtr, .. args.Select(a => a.Value.Value)];

        var res = _ctx.Builder.BuildCall2(method.Signature.Type, callee, raw);
        return new TypedValue(res, method.Signature.ReturnType);
    }

    private TypedValue HandleModuleCall(AstCall call, ModuleType mod, string name)
    {
        if (!mod.ModuleContext.CurrentScope.TryLookup(name, out var sym))
            return Fail<TypedValue>($"no function '{name}' in module '{mod.Name}'", DiagnosticKind.ATTRIBUTE, call);

        if (sym.AccessLevel == AccessLevel.PRIVATE)
            return Fail<TypedValue>($"cannot access private function '{name}' in module '{mod.Name}'",
                DiagnosticKind.ATTRIBUTE, call.CallableName);

        if (sym.Type is not CallableType fn)
            return Fail<TypedValue>($"'{name}' in module '{mod.Name}' is not callable", DiagnosticKind.TYPE, call);

        var args = ResolveArgs(call, fn);
        var raw = args.Select(a => a.Value.Value).ToList();
        CheckUnsafe(fn, call.CallableName);
        LLVMValueRef alloc = default;
        StructType? retStruct = fn.IsExtern ? fn.ReturnType as StructType : null;

        if (retStruct != null)
        {
            alloc = _ctx.BuildEntryAlloca(retStruct.LlvmStructType, "_struct");
            raw.Insert(0, alloc);
        }

        var res = _ctx.Builder.BuildCall2(fn.Type, sym.Pointer, raw.ToArray());
        if (retStruct != null)
        {
            res = _ctx.Builder.BuildLoad2(retStruct.LlvmStructType, alloc, "load");
        }
        return new TypedValue(res, fn.ReturnType);
    }

    private void CheckUnsafe(CallableType fn, AstNode fallbackNode)
    {
        if (!_ctx.CurrentScope.IsUnsafe && fn.IsUnsafe)
        {
            _ctx.Fail("unsafe method/function requires unsafe context", DiagnosticKind.TYPE, fallbackNode);
        }
    }

    private (LLVMValueRef? ThisPtr, ICompositeType? Type, ModuleType? moduleType) ResolveReceiver(AstNode node,
        AstCall call)
    {
        if (new LValueResolver(_ctx).TryResolveLValue(node, out var lval))
        {
            if (lval.Type is StructType st)
                return (lval.Pointer, st, null);

            if (lval.Type is ReferenceType refType && lval.Type is ICompositeType compositeType)
            {
                var ptr = _ctx.Builder.BuildLoad2(refType.Type, lval.Pointer, "this_ptr");
                var val = UpgradeWeakReference(new TypedValue(ptr, refType, lval.IsWeak));
                return (val.Value, compositeType, null);
            }

            Fail(
                $"Cannot call member on non-composite type '{lval.Type.Name}'", DiagnosticKind.TYPE, call);
        }

        var left = new ExpressionDispatcher(_ctx).EmitExpression(node);
        if (left.Type is StructType rvalStruct)
        {
            var tmp = _ctx.BuildEntryAlloca(rvalStruct.LlvmStructType, "tmp_struct_this");
            _ctx.Builder.BuildStore(left.Value, tmp);
            return (tmp, rvalStruct, null);
        }

        if (left.Type is ReferenceType && left.Type is ICompositeType rvalComposite)
        {
            var val = UpgradeWeakReference(left);
            return (val.Value, rvalComposite, null);
        }

        if (left.Type is ModuleType moduleType)
        {
            return (null, null, moduleType);
        }

        if (left.Type is WrappedCompositeType wrappedCompositeType)
        {
            return (null, wrappedCompositeType.Type, null);
        }

        return Fail<(LLVMValueRef?, ICompositeType?, ModuleType?)>(
            $"Cannot call member on non-composite type '{left.Type.Name}'", DiagnosticKind.TYPE, call);
    }

    public static LLVMValueRef ResolveMethodCallee(CodeGenContext ctx, ICompositeType type, LLVMValueRef thisPtr, ClassMethod method)
    {
        if (method.VTableIndex >= 0 && type is ClassType)
        {
            var ptr = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);
            var vptr = ctx.Builder.BuildStructGEP2(type.LlvmStructType, thisPtr, 0, "vptr_slot");
            var vtable = ctx.Builder.BuildLoad2(ptr, vptr, "vtable");
            LLVMValueRef[] idx =
                [LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)method.VTableIndex, false)];
            var slot = ctx.Builder.BuildGEP2(ptr, vtable, idx, "slot_ptr");
            return ctx.Builder.BuildLoad2(ptr, slot, $"{method.Name}_fn");
        }

        var callee = ctx.Module.GetNamedFunction(method.Signature.FullName);
        if (callee.Handle == IntPtr.Zero)
            throw new Exception($"Method {method.Signature.FullName} not found");

        return callee;
    }

    private LLVMValueRef ResolveBaseCallee(ClassType parent, ClassMethod method)
    {
        if ((method.IsVirtual || method.IsOverride) && method.VTableIndex >= 0 && parent.VTableGlobal.Handle != IntPtr.Zero)
        {
            var ptr = LLVMTypeRef.CreatePointer(_ctx.Context.Int8Type, 0);
            LLVMValueRef[] idx =
                [LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, (ulong)method.VTableIndex, false)];
            var slot = _ctx.Builder.BuildGEP2(ptr, parent.VTableGlobal, idx, "slot_ptr");
            return _ctx.Builder.BuildLoad2(ptr, slot, $"{method.Name}_fn");
        }

        var callee = _ctx.Module.GetNamedFunction(method.Signature.FullName);
        if (callee.Handle == IntPtr.Zero)
            throw new Exception($"Method {method.Signature.FullName} not found");

        return callee;
    }

    private TypedValue UpgradeWeakReference(TypedValue val)
    {
        if (!val.IsWeak)
            return val;

        var strong = _ctx.HeapControl.BuildUpgradeWeak(val.Value);
        var upgraded = new TypedValue(strong, val.Type, false);
        _ctx.HeapControl.TrackTemp(upgraded);
        return upgraded;
    }

    private ArgumentInfo[] ResolveArgs(AstCall call, CallableType fn) =>
        ArgumentResolver.Resolve(
            _ctx,
            call.Arguments,
            fn.ParametersType,
            call,
            "Function",
            fn.Type.IsFunctionVarArg,
            fn.IsExtern && fn.ReturnType is StructType, fn.IsExtern);
}
