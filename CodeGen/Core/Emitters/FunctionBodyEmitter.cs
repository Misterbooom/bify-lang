#nullable enable
using System;
using System.Collections.Generic;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Statements;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Emitters;

public class FunctionBodyEmitter(CodeGenContext ctx) : CodeGenBase(ctx)
{

    public void Emit(
        LLVMValueRef function,
        CallableType callableType,
        AstNode? body,
        bool isStatic = false,
        ICompositeType? declaringClass = null)
    {
        bool isMethod = callableType.IsMethod;
        bool isDestructor = isMethod && callableType.Name == DestructorSynthesizer.DestructorName;
        bool isConstructor = isMethod && callableType.Name == "constructor";
        var returnType = callableType.ReturnType;

        LLVMBasicBlockRef? dtorCleanup = null;

        var entry = function.AppendBasicBlock("entry");
        if (isDestructor)
            dtorCleanup = function.AppendBasicBlock("dtorCleanup");

        _ctx.Builder.PositionAtEnd(entry);
        _ctx.FunctionEntry = entry;
        _ctx.FunctionReturnType = returnType;

        using (_ctx.EnterScope())
        {
            _ctx.CurrentScope.FunctionName = function.Name;
            _ctx.CurrentScope.IsUnsafe = callableType.IsUnsafe;
            BindParameters(function, callableType, declaringClass, isStatic);
            _ctx.CurrentScope.IsDestructor = isDestructor;
            bool hasBaseCall = isConstructor && HasBaseCall(body as AstBlock);
            _ctx.CurrentScope.IsConstructor = isConstructor;
            _ctx.CurrentScope.AllowBaseCall = hasBaseCall;
            if (isConstructor && declaringClass != null)
            {
                if (!_ctx.CurrentScope.TryLookup("this", out var thisSym))
                    throw new InvalidOperationException("ThisSym fucked up.");
                var loaded = _ctx.Builder.BuildLoad2(thisSym.Type.Type, thisSym.Pointer, "this_loaded");
                InstanceBuilder.InitFields(_ctx, declaringClass, loaded, hasBaseCall);
            }

            if (body is AstBlock block)
            {
                new StatementDispatcher(_ctx).EmitBlock(block);
            }
        }

        if (isDestructor && dtorCleanup.HasValue && _ctx.Builder.InsertBlock.Terminator.Handle == IntPtr.Zero)
        {
            _ctx.Builder.BuildBr(dtorCleanup.Value);
        }
        if (isDestructor && declaringClass != null)
        {
            EmitDestructorFieldCleanups(function, declaringClass as ClassType);
        }
        else if (_ctx.Builder.InsertBlock.Terminator.Handle == IntPtr.Zero)
        {
            if (returnType.Type.Kind == LLVMTypeKind.LLVMVoidTypeKind)
            {
                _ctx.Builder.BuildRetVoid();
            }
            else if (!_ctx.Builder.InsertBlock.HasPredecessors() &&
                     _ctx.Builder.InsertBlock.Handle != entry.Handle)
            {
                _ctx.Builder.InsertBlock.Delete();
            }
            else
            {
                _ctx.Builder.BuildUnreachable();
            }
        }
    }

    private void EmitDestructorFieldCleanups(LLVMValueRef function, ClassType declaringClass)
    {

        var dtorCleanup = function.GetBasicBlock("dtorCleanup");
        _ctx.Builder.PositionAtEnd(dtorCleanup);
        var thisVal = function.GetParam(0);
        foreach (var field in declaringClass.Fields.Values)
        {
            if (field.IsPoison || field.IsStatic || field.DeclaringType.FullName != declaringClass.FullName)
                continue;

            if (field.Type.IsReference)
            {
                var fieldPtr = MemberResolver.ResolveFieldPtr(_ctx, declaringClass, thisVal, field);
                var fieldVal = _ctx.Builder.BuildLoad2(field.Type.Type, fieldPtr, field.Name);
                if (field.IsWeak)
                    _ctx.HeapControl.BuildReleaseWeak(fieldVal);
                else
                    _ctx.HeapControl.BuildReleaseStrong(fieldVal);
            }
            else if (field.Type is UnionType unionType)
            {
                var fieldPtr = MemberResolver.ResolveFieldPtr(_ctx, declaringClass, thisVal, field);
                unionType.Release(_ctx, fieldPtr);
            }
        }

        EmitParentDestructorCall(declaringClass, thisVal);
        _ctx.Builder.BuildRetVoid();
    }


    private void EmitParentDestructorCall(ClassType declaringClass, LLVMValueRef thisVal)
    {
        if (declaringClass.Parent == null)
            return;

        var parentDtor = _ctx.Module.GetNamedFunction(NameMangler.GenerateMethodName(declaringClass.Parent.ModuleName, declaringClass.Parent.Name, "destructor"));
        if (parentDtor.Handle == IntPtr.Zero)
            return;

        var dtorType = LLVMTypeRef.CreateFunction(_ctx.Context.VoidType, [thisVal.TypeOf]);
        _ctx.Builder.BuildCall2(dtorType, parentDtor, [thisVal]);
    }

    private void BindParameters(LLVMValueRef function, CallableType callableType, ICompositeType? declaringClass, bool isStatic = false)
    {
        uint offset = 0;
        if (callableType.IsMethod && !isStatic && declaringClass != null)
        {
            var thisType = (BifyType)declaringClass;
            var thisVal = function.GetParam(0);
            thisVal.Name = "this";
            LLVMValueRef ptr;
            if (declaringClass is StructType)
            {
                ptr = thisVal;
            }
            else
            {
                var alloca = _ctx.Builder.BuildAlloca(thisType.Type, "this");
                _ctx.Builder.BuildStore(thisVal, alloca);
                ptr = alloca;
            }

            _ctx.CurrentScope.Define("this", ptr, thisType, false);
            offset = 1;
        }

        for (uint i = 0; i < callableType.ParametersType.Length; i++)
        {
            var param = callableType.ParametersType[i];
            var paramVal = function.GetParam(i + offset);
            paramVal.Name = param.Name;
            var alloca = _ctx.Builder.BuildAlloca(param.Type.Type, param.Name);
            _ctx.Builder.BuildStore(paramVal, alloca);

            if (param.Type.IsReference)
            {
                _ctx.HeapControl.BuildRetainStrong(paramVal);
            }
            else if (param.Type is UnionType unionType)
            {
                unionType.Retain(_ctx, alloca);
            }

            _ctx.CurrentScope.Define(param.Name, alloca, param.Type, param.IsConst);
        }
    }

    private static bool HasBaseCall(AstBlock? block)
    {
        if (block == null || block.ChildNodes.Count == 0)
            return false;

        var first = block.ChildNodes[0] is AstLine line ? line.Child : block.ChildNodes[0];
        return first is AstCall { CallableName: AstIdentifier { Name: "base" } };
    }
}
