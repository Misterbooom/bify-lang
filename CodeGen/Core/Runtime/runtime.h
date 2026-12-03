#ifndef STDC_H
#define STDC_H
#include <stddef.h>
typedef struct StackFrame
{
    int line;
    const char *file;

} StackFrame;

void __bify_writeLine(int space, const char *file, int targetLine);
void __bify_panic(const char *message, int line);
void __bify_pushFrame(int line, const char *file);
void *__bify_gc_alloc(size_t size, void *vtable);
void __bify_gc_retainStrong(void *ptr);
void __bify_gc_retainWeak(void *ptr);
void __bify_gc_releaseWeak(void *ptr);
void __bify_gc_releaseStrong(void *ptr);
void *__bify_gc_upgradeWeak(void *ptr);
void __bify_printStackTrace();
void* __bify_raw_alloc(size_t size);
void __bify_raw_free(void* ptr);
#endif // STDC_H