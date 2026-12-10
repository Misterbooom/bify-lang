#nullable enable
using System.Collections.Generic;
using BifyLang.CodeGen.Core.Types.Data;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core;

public sealed class VTableSlot
{
    public required string MethodName { get; init; }
    public required ClassMethod Method { get; set; }
    public int Index { get; init; }
}

public class VTable
{
    private readonly List<VTableSlot?> _slots = [null, null];
    public LLVMValueRef GlobalValue { get; private set; }
    public LLVMTypeRef GlobalType { get; private set; }

    public IReadOnlyList<VTableSlot> Slots => _slots;

    public bool TryFind(string methodName, out VTableSlot? slot)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i]?.MethodName == methodName)
            {
                slot = _slots[i];
                return true;
            }
        }
        slot = null;
        return false;
    }

    public void Replace(int index, ClassMethod method)
    {
        _slots[index] = new VTableSlot
        {
            MethodName = method.Name,
            Method = method,
            Index = index
        };
    }

    public int AddMethod(ClassMethod method)
    {
        var existing = _slots.FindIndex(x => x != null && x.MethodName == method.Name);

        if (existing >= 0)
        {
            _slots[existing].Method = method;
            return existing;
        }

        var slot = _slots.Count;

        _slots.Add(new VTableSlot
        {
            MethodName = method.Name,
            Method = method,
            Index = slot
        });

        return slot;
    }

    public VTable Clone()
    {
        var copy = new VTable();
        copy._slots.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (slot == null)
            {
                copy._slots.Add(null);
                continue;
            }
            copy._slots.Add(new VTableSlot
            {
                MethodName = slot.MethodName,
                Method = slot.Method,
                Index = slot.Index
            });
        }
        return copy;
    }

    public void SetGlobal(LLVMValueRef valueRef, LLVMTypeRef typeRef)
    {
        GlobalValue = valueRef;
        GlobalType = typeRef;
    }


}
