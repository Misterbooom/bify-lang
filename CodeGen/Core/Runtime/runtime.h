#ifndef STDC_H
#define STDC_H
#include <stddef.h>
#include <stdint.h>

typedef struct {
    void **vtable;
    uint32_t strong_count;
    uint32_t weak_count;
} ArcReference;

typedef struct {
    ArcReference base;
    void *data;
    size_t len;
    size_t cap;
    size_t element_size;
} ArrayReference;

typedef struct StackFrame
{
    int line;
    const char *file;

} StackFrame;

void __bify_writeLine(int space, const char *file, int targetLine);
void __bify_panic(const char *message, int line);
void __bify_pushFrame(int line, const char *file);
void *__bify_gc_alloc(size_t size, void *vtable, int line);
void __bify_gc_retainStrong(void *ptr, int line);
void __bify_gc_retainWeak(void *ptr);
void __bify_gc_releaseWeak(void *ptr, int line);
void __bify_gc_releaseStrong(void *ptr, int line);
void *__bify_gc_upgradeWeak(void *ptr);
int64_t gc_getLiveObjects(void);
int64_t gc_getLiveBlocks(void);
void __bify_printStackTrace();
void* __bify_raw_alloc(size_t size);
void __bify_raw_free(void* ptr);
typedef enum {
    ARRAY_ELEM_NONE = 0,
    ARRAY_ELEM_ARC = 1,
    ARRAY_ELEM_UNION = 2,
} ArrayElemKind;

void __bify_array_elem_retain(ArrayReference *array, void *slotPtr, int elemKind, int line);
void __bify_array_elem_release(ArrayReference *array, void *slotPtr, int elemKind, int line);
void __bify_array_grow(ArrayReference *array, int line);
void __bify_array_add(ArrayReference *array, void *itemPtr, int elemKind, int line);
void __bify_array_insert(ArrayReference *array, void *itemPtr, size_t index, int elemKind, int line);
void __bify_array_remove(ArrayReference *array, size_t index, int elemKind, int line);
ArrayReference *__bify_array_slice(ArrayReference *array, size_t start, size_t end, int elemKind, int line);
#endif // STDC_H