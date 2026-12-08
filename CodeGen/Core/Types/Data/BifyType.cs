#nullable enable

using BifyLang.CodeGen.Core.Context;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class BifyType
{

    public string Name { get; private set; }

    public LLVMTypeRef Type { get; private set; }
    public bool IsPoison { get; init; }

    public BifyType(string name, LLVMTypeRef type)
    {
        Name = name;
        Type = type;
    }

    public virtual bool IsReference => false;

    public bool IsSignedInteger => Name is "i8" or "i16" or "i32" or "i64";
    public bool IsUnsignedInteger => Name is "u8" or "u16" or "u32" or "u64";
    public bool IsInteger => IsSignedInteger || IsUnsignedInteger;

    public uint IntegerBitWidth => Name switch
    {
        "i8" or "u8" => 8,
        "i16" or "u16" => 16,
        "i32" or "u32" => 32,
        "i64" or "u64" => 64,
        _ => 0
    };

    public bool IsArcAssignableFrom(BifyType valueType) =>
        IsReference && (valueType.IsReference || valueType.Name == "null");

    public static BifyType CreateI8(CodeGenContext ctx) =>
        new("i8", ctx.Context.Int8Type);

    public static BifyType CreateI16(CodeGenContext ctx) =>
        new("i16", ctx.Context.Int16Type);

    public static BifyType CreateI32(CodeGenContext ctx) =>
        new("i32", ctx.Context.Int32Type);

    public static BifyType CreateI64(CodeGenContext ctx) =>
        new("i64", ctx.Context.Int64Type);

    public static BifyType CreateU8(CodeGenContext ctx) =>
        new("u8", ctx.Context.Int8Type);

    public static BifyType CreateU16(CodeGenContext ctx) =>
        new("u16", ctx.Context.Int16Type);

    public static BifyType CreateU32(CodeGenContext ctx) =>
        new("u32", ctx.Context.Int32Type);

    public static BifyType CreateU64(CodeGenContext ctx) =>
        new("u64", ctx.Context.Int64Type);

    public static BifyType CreateFloat(CodeGenContext ctx)
    {
        return new BifyType(
            "float",
            ctx.Context.FloatType
        );
    }

    public static BifyType CreateBool(CodeGenContext ctx)
    {
        return new BifyType(
            "bool",
            ctx.Context.Int1Type
        );
    }

    public static BifyType CreateVoid(CodeGenContext ctx)
    {
        return new BifyType(
            "void",
            ctx.Context.VoidType
        );
    }

    public static BifyType CreateString(CodeGenContext ctx)
    {
        return new BifyType(
            "string",
            LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0)
        );
    }

    public static BifyType CreateNull(CodeGenContext ctx)
    {
        return new BifyType(
            "null",
            LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0)
        );
    }

    public static BifyType CreateDouble(CodeGenContext ctx)
    {
        return new BifyType(
            "double",
            ctx.Context.DoubleType);
    }

    public static PointerType CreatePointer(BifyType innerType, CodeGenContext ctx)
    {
        return new PointerType($"{innerType.Name}*",LLVMTypeRef.CreatePointer(innerType.Type, 0), innerType);
    }

    public static BifyType CreateRawPointer(CodeGenContext ctx)
    {
        return new RawPointerType(CreateVoid(ctx), LLVMTypeRef.CreatePointer(ctx.Context.VoidType, 0));
    }
    public override int GetHashCode() =>
        Name.GetHashCode();

    public override string ToString() =>
        $"{Name}:{GetType().Name}:{Type}";
}


