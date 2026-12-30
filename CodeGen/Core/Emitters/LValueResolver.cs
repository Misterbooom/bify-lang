#nullable enable
using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Emitters;

public readonly record struct LValue(
    LLVMValueRef Pointer,
    BifyType Type,
    bool IsConstant,
    bool IsWeak,
    ClassField? Field = null,
    ICompositeType? DeclaringType = null
);

public class LValueResolver(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public bool TryResolveLValue(AstNode node, out LValue lvalue)
    {
        lvalue = default;
        return node switch
        {
            AstIdentifier id => TryResolveIdentifier(id, out lvalue),
            AstMemberAccess memberAccess => TryResolveMemberAccess(memberAccess, strict: false, out lvalue),
            _ => false
        };
    }


    public LValue ResolveLValue(AstNode node)
    {
        if (node is AstIdentifier id)
            return ResolveIdentifierStrict(id);
        if (node is AstMemberAccess memberAccess)
        {
            TryResolveMemberAccess(memberAccess, strict: true, out var lvalue);
            return lvalue;
        }

        if (node is AstIndexOperator indexOperator)
        {
            TryResolveIndexOperator(indexOperator, strict: true, out var lvalue);
            return lvalue;
        }

        return Fail<LValue>($"cannot assign to '{node.Token.Value}'", DiagnosticKind.TYPE, node);
    }

    private bool TryResolveIndexOperator(AstIndexOperator indexOperator, bool strict, out LValue lvalue)
    {
        lvalue = default;
        LValue targetValue;
        if (strict)
            targetValue = ResolveLValue(indexOperator.TargetNode);
        else
        {
            if (!TryResolveLValue(indexOperator.TargetNode, out targetValue))
            {
                return false;
            }
        }


        var pointer = _ctx.Builder.BuildLoad2(targetValue.Type.Type, targetValue.Pointer,
            $"loaded_{targetValue.Type.Name}");
        _ctx.RuntimePanic.EmitNullCheck(pointer, indexOperator.TargetNode);
        var indexValue = new ExpressionDispatcher(_ctx).EmitExpression(indexOperator.IndexNode);
        if (!indexValue.Type.IsInteger)
            return Fail<bool>($"index must be an integer, found '{indexValue.Type.Name}'", DiagnosticKind.TYPE,
                indexOperator.IndexNode);

        var targetIndexType = indexValue.Type.IsSignedInteger
            ? BifyType.CreateI64(_ctx)
            : BifyType.CreateU64(_ctx);
        indexValue = TypeCaster.ImplicitCast(_ctx, indexValue, targetIndexType);
        if (targetValue.Type is PointerType pointerType && pointerType is not RawPointerType)
        {
            if (strict && !_ctx.CurrentScope.IsUnsafe)
            {
                return Fail<bool>("pointer operations require unsafe context", DiagnosticKind.TYPE,
                    indexOperator.TargetNode);
            }


            var ptr = _ctx.Builder.BuildGEP2(pointerType.InnerType.Type, pointer, [indexValue.Value],
                "ptr_offset".AsSpan());

            lvalue = new LValue(ptr, pointerType.InnerType, false, false);
            return true;
        }

        if (targetValue.Type is not ArrayType arrType)
        {
            if (strict)
                return Fail<bool>($"index operator '[]' requires an array not '{targetValue.Type.Name}'",
                    DiagnosticKind.TYPE, indexOperator);
            else
                return false;
        }


        var element = ResolveArrayElement(arrType, pointer, indexValue.Value, indexOperator.IndexNode);
        lvalue = new LValue(element, arrType.ItemType, false, false);
        return true;
    }

    public LLVMValueRef ResolveArrayElement(ArrayType arrType, LLVMValueRef arrPointer, LLVMValueRef index,
        AstNode fallbackNode)
    {
        var index64 = _ctx.Builder.BuildSExt(index, _ctx.Context.Int64Type, "idx64");
        var lengthValue = arrType.LoadLen(_ctx, arrPointer);
        var condition = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, index64, lengthValue);
        _ctx.RuntimePanic.EmitPanicIf(condition, "array index out of bounds.", fallbackNode, "out_of_bounds",
            "in_bounds");
        var loadedData = arrType.LoadData(_ctx, arrPointer);
        var gep = _ctx.Builder.BuildInBoundsGEP2(arrType.ItemType.Type, loadedData, [index64]);
        return gep;
    }

    private bool TryResolveIdentifier(AstIdentifier id, out LValue lvalue)
    {
        lvalue = default;
        string name = id.Name;
        if (name is "true" or "false" or "null")
            return false;
        if (_ctx.CurrentScope.TryLookup(name, out var symbol))
        {
            if (symbol.IsPoison)
                AbortPoison();
            if (symbol.Type.Type.Kind == LLVMTypeKind.LLVMFunctionTypeKind)
                return false;
            if (symbol.Pointer == null || symbol.Pointer.Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("symbol pointer cant be null");
            }

            BifyDebug.Log($"Symbol ponter: {symbol.Pointer}");
            BifyType type = symbol.Type;
            LLVMValueRef pointer = symbol.Pointer;
            if (symbol.Type is RefType refType)
            {
                pointer = _ctx.Builder.BuildLoad2(refType.Type, pointer, "loaded_ref");
                type = refType.InnerType;
            }

            lvalue = new LValue(pointer, type, symbol.IsConstant, symbol.IsWeak);
            return true;
        }

        if (MemberResolver.TryResolveThisField(_ctx, name, out var fieldPtr, out var field))
        {
            bool thisIsConst = _ctx.CurrentScope.TryLookup("this", out var thisSym) &&
                               thisSym.Type is StructType &&
                               thisSym.IsConstant;
            lvalue = new LValue(fieldPtr, field.Type, thisIsConst || field.IsConst, field.IsWeak, field,
                field.DeclaringType);
            return true;
        }

        return false;
    }

    private LValue ResolveIdentifierStrict(AstIdentifier id)
    {
        if (TryResolveIdentifier(id, out var lvalue))
            return lvalue;
        string name = id.Name;
        if (name is "true" or "false" or "null" ||
            _ctx.ModulesMap.ContainsKey(name) ||
            _ctx.CurrentScope.TryLookup(name, out _))
        {
            return Fail<LValue>($"cannot assign to '{name}'", DiagnosticKind.TYPE, id);
        }

        return Fail<LValue>($"undeclared identifier '{name}'", DiagnosticKind.NAME, id);
    }

    private bool TryResolveMemberAccess(AstMemberAccess memberAccess, bool strict, out LValue lvalue)
    {
        lvalue = default;
        if (memberAccess.Left is AstIdentifier modId && _ctx.ModulesMap.ContainsKey(modId.Name))
        {
            if (strict)
                Fail($"cannot assign to module member '{memberAccess.Right.Token.Value}'", DiagnosticKind.TYPE,
                    memberAccess);
            return false;
        }

        if (memberAccess.Right is not AstIdentifier memberId)
        {
            if (strict)
                Fail("expected member identifier", DiagnosticKind.SYNTAX, memberAccess);
            return false;
        }

        if (TryResolveLValue(memberAccess.Left, out var leftLValue))
            return TryResolveFieldFromLValue(memberAccess, leftLValue, memberId.Name, strict, out lvalue);

        if (TryResolveEnumType(_ctx, memberAccess.Left, out var enumType))
        {
            if (strict)
            {
                if (!enumType.Members.ContainsKey(memberId.Name))
                    Fail($"no member '{memberId.Name}' in '{enumType.Name}'", DiagnosticKind.ATTRIBUTE, memberAccess);
                Fail($"cannot assign to enum member '{enumType.Name}.{memberId.Name}'", DiagnosticKind.TYPE, memberAccess);
            }
            return false;
        }

        if (memberAccess.Left is AstIdentifier classId && TypeResolver.TryResolve(classId, _ctx, out var type) &&
            type is not ClassType)
        {
            if (strict)
                Fail($"cannot assign to  member '{memberAccess.Right.Token.Value}'", DiagnosticKind.TYPE, memberAccess);
            return false;
        }

        if (!strict)
            return false;
        return ResolveFieldFromRValue(memberAccess, memberId.Name, out lvalue);
    }

    public static bool TryResolveEnumType(CodeGenContext ctx, AstNode targetNode, out EnumType enumType)
    {
        enumType = null!;

        if (targetNode is AstIdentifier enumId)
        {
            string mangled = NameMangler.GenerateTypeName(ctx.ModuleContext.Name, enumId.Name);
            if (ctx.TypeRegistry.TryGetType(mangled, out var t) && t is EnumType localEnum)
            {
                enumType = localEnum;
                return true;
            }
        }
        else if (targetNode is AstMemberAccess { Left: AstIdentifier leftModId, Right: AstIdentifier rightEnumId } &&
                 ctx.ModulesMap.ContainsKey(leftModId.Name))
        {
            string mangled = NameMangler.GenerateTypeName(leftModId.Name, rightEnumId.Name);
            if (ctx.TypeRegistry.TryGetType(mangled, out var t2) && t2 is EnumType importedEnum)
            {
                if (!importedEnum.Flags.HasFlag(TypeFlags.PUBLIC) && ctx.ModuleContext.Name != importedEnum.ModuleName)
                {
                    return ctx.Fail<bool>(
                        $"cannot access private type '{importedEnum.Name}' in module '{importedEnum.ModuleName}'",
                        DiagnosticKind.ATTRIBUTE,
                        targetNode);
                }

                enumType = importedEnum;
                return true;
            }
        }

        return false;
    }

    private bool TryResolveFieldFromLValue(
        AstMemberAccess memberAccess,
        LValue leftLValue,
        string memberName,
        bool strict,
        out LValue lvalue)
    {
        lvalue = default;
        BifyDebug.Log($"lValie type =  {leftLValue.Type}, {memberName}");
        if (leftLValue.Type is WrappedCompositeType wpt)
        {
            if (TryLookupField(memberAccess, wpt.Type, memberName, strict, out var staticField))
            {
                return true;
            }
        }

        if (leftLValue.Type is not ICompositeType compositeType)
        {
            if (strict)
                Fail($"type '{leftLValue.Type.Name}' has no members", DiagnosticKind.TYPE,
                    memberAccess);
            return false;
        }


        if (!TryLookupField(memberAccess, compositeType, memberName, strict, out var field))
            return false;
        var basePtr = compositeType is StructType
            ? leftLValue.Pointer
            : LoadAndUpgradeClassPtr(leftLValue);
        bool baseIsConst = compositeType is StructType && leftLValue.IsConstant;
        lvalue = BuildFieldLValue(compositeType, basePtr, baseIsConst, field, memberAccess);
        return true;
    }

    private bool ResolveFieldFromRValue(AstMemberAccess memberAccess, string memberName, out LValue lvalue)
    {
        lvalue = default;
        var leftVal = new ExpressionDispatcher(_ctx).EmitExpression(memberAccess.Left);
        if (leftVal.Type is StructType)
            Fail("cannot assign to field of temporary struct", DiagnosticKind.TYPE, memberAccess);
        if (leftVal.Type is WrappedCompositeType wpt)
        {
            if (TryLookupField(memberAccess, wpt.Type, memberName, true, out var staticField) && staticField.IsStatic)
            {
                lvalue = BuildFieldLValue(wpt.Type, default, baseIsConst: false, staticField, memberAccess);
                return true;
            }

            return Fail<bool>($"cannot find static field '{memberName}' in class '{wpt.Type.Name}'",
                DiagnosticKind.ATTRIBUTE, memberAccess.Left);
        }

        if (leftVal.Type is not (ReferenceType refType and ICompositeType refComposite))
            return Fail<bool>($"type '{leftVal.Type.Name}' has no members", DiagnosticKind.TYPE,
                memberAccess);
        TryLookupField(memberAccess, refComposite, memberName, strict: true, out var field);
        var basePtr = leftVal.Value;
        if (leftVal.IsWeak)
        {
            basePtr = _ctx.HeapControl.BuildUpgradeWeak(basePtr);
            _ctx.HeapControl.TrackTemp(new TypedValue(basePtr, refType, false));
        }

        lvalue = BuildFieldLValue(refComposite, basePtr, baseIsConst: false, field, memberAccess);
        return true;
    }

    private bool TryLookupField(
        AstMemberAccess memberAccess,
        ICompositeType compositeType,
        string memberName,
        bool strict,
        out ClassField field)
    {
        if (compositeType.Fields.TryGetValue(memberName, out field!))
        {
            if (field.IsPoison)
                AbortPoison();
            return true;
        }

        if (strict)
        {
            if (compositeType.Methods.ContainsKey(memberName))
                Fail($"cannot assign to method '{memberName}'", DiagnosticKind.TYPE, memberAccess);
            Fail($"no member '{memberName}' in '{compositeType.Name}'", DiagnosticKind.ATTRIBUTE, memberAccess);
        }

        return false;
    }

    private LValue BuildFieldLValue(ICompositeType compositeType, LLVMValueRef basePtr, bool baseIsConst,
        ClassField field, AstMemberAccess memberAccess)
    {
        MemberResolver.CheckAccess(_ctx, compositeType, field.AccessLevel, field.Name);
        if (compositeType is ReferenceType && !field.IsStatic)
            _ctx.RuntimePanic.EmitNullCheck(basePtr, memberAccess);
        var fieldPtr = MemberResolver.ResolveFieldPtr(_ctx, compositeType, basePtr, field);
        bool isConst = compositeType is StructType ? baseIsConst || field.IsConst : field.IsConst;
        return new LValue(fieldPtr, field.Type, isConst, field.IsWeak, field, compositeType);
    }

    private LLVMValueRef LoadAndUpgradeClassPtr(LValue classLValue)
    {
        var loaded = _ctx.Builder.BuildLoad2(classLValue.Type.Type, classLValue.Pointer, "obj_ptr");
        if (!classLValue.IsWeak)
            return loaded;
        var upgraded = _ctx.HeapControl.BuildUpgradeWeak(loaded);
        _ctx.HeapControl.TrackTemp(new TypedValue(upgraded, classLValue.Type, false));
        return upgraded;
    }
}
