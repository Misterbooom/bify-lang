using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using LLVMSharp;
using LLVMSharp.Interop;
using PointerType = BifyLang.CodeGen.Core.Types.Data.PointerType;
using StructType = BifyLang.CodeGen.Core.Types.Data.StructType;

namespace BifyLang.CodeGen.Core.Runtime;

public class ShimGenerator(CodeGenContext ctx) : CodeGenBase(ctx)

{
    Dictionary<string, string> _cTypeMap = new()
    {
        ["i8"] = "int8_t",
        ["i16"] = "int16_t",
        ["i32"] = "int32_t",
        ["i64"] = "int64_t",
        ["u8"] = "uint8_t",
        ["u16"] = "uint16_t",
        ["u32"] = "uint32_t",
        ["u64"] = "uint64_t",
        ["float"] = "float",
        ["double"] = "double",
        ["bool"] = "bool",
        ["void"] = "void",
        ["null"] = "void*",
        ["ptr"] = "void*"
    };

    private readonly HashSet<StructType> _structs = [];
    private readonly Dictionary<string, CallableType> _functions = new();
    private readonly StringBuilder _sb = new();

    public (LLVMValueRef, CallableType) AddFunction(CallableType function, bool isVariadic)
    {
        var hasStruct = function.ReturnType is StructType;
        if (function.ReturnType is ReferenceType)
        {
            _ctx.Fail($"extern functions cant have type '{function.ReturnType.Name}' as parameter type", DiagnosticKind.TYPE);
        }

        var shimParams = function.ParametersType.ToArray();
        for (int i = 0; i < shimParams.Length; i++)
        {
            var parameterInfo = shimParams[i];
            if (parameterInfo.Type is StructType)
            {
                shimParams[i] =
                    parameterInfo with
                    {
                        Type = BifyType.CreatePointer(parameterInfo.Type, _ctx)
                    };

                hasStruct = true;
            }
            else if (parameterInfo.Type is RefType refType)
            {
                shimParams[i] =
                    parameterInfo with
                    {
                        Type = BifyType.CreatePointer(refType.InnerType, _ctx)
                    };
            }
        }

        LLVMValueRef funcValue;
        if (hasStruct)
        {
            CollectStructs(function.ReturnType);
            foreach (var param in function.ParametersType)
            {
                CollectStructs(param.Type);
            }

            var retType = function.ReturnType;
            var funcParams = shimParams.ToList();
            if (retType is StructType st)
            {
                funcParams.Insert(0,
                    new ParameterInfo("__bify_out", BifyType.CreatePointer(st, _ctx), true, null));
                retType = BifyType.CreateVoid(_ctx);
            }

           var funcType = LLVMTypeRef.CreateFunction(
                retType.Type,
                funcParams.Select(i => i.Type.Type).ToArray(),
                isVariadic);

            string shimName = $"__bify_shim_{function.Name}";
            var existingShim = _ctx.Module.GetNamedFunction(shimName);
            funcValue = existingShim.Handle != System.IntPtr.Zero
                ? existingShim
                : _ctx.Module.AddFunction(shimName, funcType);
            _functions.TryAdd(function.Name, function);

            return (funcValue,
                new CallableType(
                    shimName,
                    shimName,
                    funcParams.ToArray(),
                    function.ReturnType,
                    funcType,
                    function.IsUnsafe,
                    function.IsExtern));
        }
        else
        {
            var funcType = LLVMTypeRef.CreateFunction(
                function.ReturnType.Type,
                function.ParametersType.Select(i => i.Type.Type).ToArray(),
                isVariadic);

            var existingFn = _ctx.Module.GetNamedFunction(function.Name);
            funcValue = existingFn.Handle != System.IntPtr.Zero
                ? existingFn
                : _ctx.Module.AddFunction(function.Name, function.Type);
            return (funcValue,
                new CallableType(function.Name, function.FullName, function.ParametersType, function.ReturnType,
                    funcType, function.IsUnsafe, function.IsExtern, function.IsMethod));
        }

        return (funcValue, function);
    }

    public void CollectStructs(BifyType type)
    {
        CollectStructs(type, []);
    }

    private void CollectStructs(BifyType type, HashSet<StructType> visited)
    {
        while (true)
        {
            if (type is PointerType ptr)
                type = ptr.InnerType;
            else if (type is RefType refType)
                type = refType.InnerType;
            else
                break;
        }

        if (type is not StructType structType)
            return;

        if (_structs.Contains(structType) || !visited.Add(structType))
            return;

        foreach (var field in structType.Fields.Values.OrderBy(f => f.Type is StructType ? 0 : 1))
        {
            CollectStructs(field.Type, visited);
        }

        _structs.Add(structType);
    }

    public string? Generate()
    {
        if (_functions.Count == 0)
            return null;

        _sb.AppendLine("""
                       #include <stdint.h>
                       #include <stdbool.h>
                       """);
        foreach (var structType in _structs)
        {
            string cName = NameToC(structType.FullName);
            _sb.AppendLine($"typedef struct {cName} {cName};");
        }

        foreach (var structType in _structs)
        {
            _sb.AppendLine(StructToC(structType));
        }

        foreach (var callableType in _functions.Values)
        {
            _sb.AppendLine(FunctionToC(callableType));
        }

        BifyDebug.Log($"Shim:\n{_sb}");
        string tempPath = Path.GetTempFileName();
        File.WriteAllText(tempPath, _sb.ToString());
        return tempPath;
    }

    private string StructToC(StructType structType)
    {
        StringBuilder fields = new StringBuilder();

        foreach (var field in structType.Fields)
        {
            fields.AppendLine($"{TypeToC(field.Value.Type)} {field.Key};");
        }

        return $$"""

                 struct {{NameToC(structType.FullName)}}
                 {
                       {{
                           fields
                       }}
                 };
                 """;
    }

    private string FunctionToC(CallableType function)
    {
        string retType = TypeToC(function.ReturnType);
        string args = ParamsToC(function.ParametersType, false);

        string funcExtern = $"extern {retType} {function.Name}({args});";
        if (function.ReturnType is ReferenceType)
        {
            _ctx.Fail($"extern functions cant have '{function.ReturnType.Name}' as return type.", DiagnosticKind.TYPE);
        }
        if (function.ReturnType is StructType)
        {
            string trailingParams = function.ParametersType.Length > 0
                ? $", {ParamsToC(function.ParametersType, true)}"
                : "";
            return $$"""
                     {{funcExtern}}
                     void __bify_shim_{{function.Name}}({{retType}}* __out_ret{{trailingParams}}){
                       *__out_ret = {{function.Name}}({{ArgsToC(function)}});
                     }
                     """;
        }

        string returnPrefix = function.ReturnType.Name == "void" ? "" : "return ";
        return $$"""
                 {{funcExtern}}
                 {{retType}} __bify_shim_{{function.Name}}({{ParamsToC(function.ParametersType, true)}}){
                   {{returnPrefix}}{{function.Name}}({{ArgsToC(function)}});
                 }
                 """;
    }

    private string NameToC(string name)
    {
        return name.Replace(".", "_");
    }

    private string ArgsToC(CallableType function)
    {
        return string.Join(", ", function.ParametersType.Select(p =>
            p.Type is StructType ? $"*{p.Name}" : p.Name));
    }

    private string ParamsToC(ParameterInfo[] parameters, bool toPtr = true)
    {
        return string.Join(", ", parameters.Select(p => $"{TypeToC(p.Type, toPtr)} {p.Name}"));
    }

    private string ParamsToC(BifyType[] parameters, string[] names, bool toPtr = true)
    {
        return string.Join(", ", parameters.Select((p, i) => $"{TypeToC(p, toPtr)} {names[i]}"));
    }

    private string TypeToC(BifyType type, bool isParam = false)
    {
        if (type is StructType structType)
        {
            if (isParam)
            {
                return $"{NameToC(structType.FullName)}*";
            }

            return NameToC(structType.FullName);
        }

        if (type is RefType refType)
        {
            return $"{TypeToC(refType.InnerType)}*";
        }

        if (type is PointerType pointerType)
        {
            if (pointerType.InnerType.Name == "i8")
            {
                return "char*";
            }

            return $"{TypeToC(pointerType.InnerType)}*";
        }

        if (type is EnumType)
        {
            return "int32_t";
        }

        return NameToC(_cTypeMap[type.Name]);
    }
}
