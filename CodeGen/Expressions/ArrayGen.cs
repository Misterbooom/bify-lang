using System;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class ArrayGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public TypedValue EmitArray(AstArray arrayNode, BifyType? expectedType = null)
    {
        if (expectedType != null && expectedType is not ArrayType)

        {
            return _ctx.Fail<TypedValue>("expected array type", DiagnosticKind.TYPE, arrayNode);
        }

        var elements = ResolveElements(arrayNode.Arguments, (ArrayType)expectedType);
        ValidateArray(elements, arrayNode, expectedType);
        var itemType = ((ArrayType)expectedType)?.ItemType ?? (elements.Length > 0 ? elements[0].Type : null);
        var arrayType = ArrayHelper.GetOrCreateArrayType(_ctx, itemType!);
        BifyDebug.Log($"Array item count: {elements.Length}");
        var instance = new InstanceBuilder(_ctx).BuildArrayInstance(arrayType, elements);
        BifyDebug.Log($"Array instance: {instance}");
        return new TypedValue(instance, arrayType);
    }

    private void ValidateArray(TypedValue[] arr, AstNode fallbackNode, BifyType? expectedType = null)
    {
        if (arr.Length == 0 && expectedType == null)
        {
            Fail("cannot resolve array item type", DiagnosticKind.TYPE, fallbackNode);
        }
        else if (arr.Length == 0)
        {
            return;
        }

        var targetType = arr[0].Type;
        if (arr.Any(i => i.Type.Name != targetType.Name))
        {
            Fail("array elements must have the same type", DiagnosticKind.TYPE, fallbackNode);
        }
    }

    private TypedValue[] ResolveElements(AstNode[] arguments, ArrayType? expectedType = null)
    {
        TypedValue[] elements = new TypedValue[arguments.Length];
        var dispatcher = new ExpressionDispatcher(ctx);
        var i = 0;
        foreach (var astNode in arguments)
        {
            TypedValue value;
            if (expectedType != null)
            {
                value = TypeCaster.ImplicitCast(_ctx, dispatcher.EmitExpression(astNode), expectedType.ItemType);
                if (expectedType.ItemType is UnionType unionType)
                {
                    var alloc = _ctx.BuildEntryAlloca(expectedType.ItemType.Type, "arrUnAl");
                    unionType.Init(_ctx, alloc, value, astNode);
                    value = new TypedValue(_ctx.Builder.BuildLoad2(unionType.Type, alloc, "lodUn"), expectedType.ItemType);
                    if (unionType.HasArc)
                        _ctx.HeapControl.TrackTemp(value);
                }
            }
            else
            {
                value = dispatcher.EmitExpression(astNode);
            }

            elements[i] = value;
            i++;
        }

        return elements;
    }
}
