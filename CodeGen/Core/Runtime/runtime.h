#ifndef STDC_H
#define STDC_H
#include <stddef.h>
typedef struct StackFrame
{
    int line;
    const char *file;

} StackFrame;

void writeLine(int space, const char *file, int targetLine);
void panic(const char *message, int line);
void pushFrame(int line, const char *file);
void *gc_alloc(size_t size, void *vtable);
void gc_retainStrong(void *ptr);
void gc_retainWeak(void *ptr);
void gc_releaseWeak(void *ptr);
void gc_releaseStrong(void *ptr);
void *gc_upgradeWeak(void *ptr);
void printStackTrace();
void* raw_alloc(size_t size);
void raw_free(void* ptr);
#endif // STDC_H