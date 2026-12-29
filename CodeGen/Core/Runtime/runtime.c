#include <inttypes.h>
#include <stdint.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

#define ARRAY_SLOT_PTR(array, index)                                                               \
    ((void *)((uint8_t *)(array)->data + (index) * (array)->element_size))

#define ARRAY_GET_PTR(array, index)                                                                \
    (*(void **)((uint8_t *)(array)->data + (index) * (array)->element_size))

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

#define STACK_SIZE 256

typedef void (*DestructorFunc)(void *);
typedef void (*ArrayElemArcFunc)(void *, int);

typedef enum {
    ARRAY_ELEM_NONE = 0,
    ARRAY_ELEM_ARC = 1,
    ARRAY_ELEM_UNION = 2,
} ArrayElemKind;

typedef struct {
    int line;
    const char *file;
} StackFrame;

static StackFrame stack[STACK_SIZE];
static int top = -1;

static int64_t gc_live_objects = 0;
static int64_t gc_live_blocks = 0;

int64_t gc_getLiveObjects(void) { return gc_live_objects; }

int64_t gc_getLiveBlocks(void) { return gc_live_blocks; }

__attribute__((destructor)) static void __bify_leak_check_destructor(void) {
    const char *env = getenv("BIFY_LEAK_CHECK");
    if (env == NULL || strcmp(env, "1") != 0) {
        return;
    }

    if (gc_live_objects != 0 || gc_live_blocks != 0) {
        fprintf(stderr,
                "ARC memory leak detected: live_objects=%" PRId64 ", live_blocks=%" PRId64 "\n",
                gc_live_objects, gc_live_blocks);
        fflush(NULL);
        _exit(99);
    }
}

void __bify_writeLine(int space, const char *file, int targetLine) {
    char res[256] = "";
    for (int i = 0; i < space && strlen(res) < sizeof(res) - 1; i++) {
        strncat(res, " ", sizeof(res) - strlen(res) - 1);
    }

    FILE *fptr = fopen(file, "r");
    if (fptr == NULL) {
        return;
    }

    int currentLine = 0;
    char line[256];
    while (fgets(line, sizeof(line), fptr) != NULL) {
        currentLine++;
        if (currentLine == targetLine) {
            strncat(res, line, sizeof(res) - strlen(res) - 1);
            break;
        }
    }

    fclose(fptr);
    printf("%s", res);
}

void __bify_printStackTrace() {
    int start = (top >= 4) ? top - 4 : 0;
    for (int i = top; i >= start; i--) {
        StackFrame frame = stack[i];
        char fileInfo[256];
        snprintf(fileInfo, sizeof(fileInfo), "      File '%s', Line: %d", frame.file, frame.line);
        printf("\x1B[31m%s\x1B[0m\n", fileInfo);
        __bify_writeLine(10, frame.file, frame.line);
    }
}

void __bify_pushFrame(int line, const char *file) {
    if (top >= STACK_SIZE - 1) {
        printf("\x1B[31mStackOverflow: Recursion depth exceeded!\x1B[0m\n");
        __bify_printStackTrace();
        fflush(NULL);
        _exit(1);
    }

    StackFrame stackFrame;
    stackFrame.line = line;
    stackFrame.file = file;
    top += 1;
    stack[top] = stackFrame;
}

void __bify_popFrame() {
    if (top > -1) {
        top -= 1;
    }
}

void __bify_panic(const char *message, int line) {
    fprintf(stderr, "\x1B[31mPanic at line %d: %s\x1B[0m\n", line, message);
    fflush(NULL);
    _exit(1);
}

void *__bify_gc_alloc(size_t size, void *vtable, int line) {
    ArcReference *ref = calloc(1, size);
    if (ref == NULL) {
        __bify_panic("Out of memory during __bify_gc_alloc", line);
    }

    ref->vtable = (void **)vtable;
    ref->strong_count = 1;
    ref->weak_count = 1;
    gc_live_objects++;
    gc_live_blocks++;

    return ref;
}

void __bify_gc_retainStrong(void *ptr, int line) {
    if (ptr == NULL)
        return;

    ArcReference *ref = (ArcReference *)ptr;
    if (ref->strong_count == 0) {
        __bify_panic("ARC Use-After-Free: __bify_gc_retainStrong called on dead object!", line);
    }
    ref->strong_count++;
}

void __bify_gc_retainWeak(void *ptr) {
    if (ptr == NULL)
        return;

    ArcReference *ref = (ArcReference *)ptr;
    ref->weak_count++;
}

void __bify_gc_releaseWeak(void *ptr, int line) {
    if (ptr == NULL)
        return;

    ArcReference *ref = (ArcReference *)ptr;
    if (ref->weak_count == 0) {
        __bify_panic("ARC Double Free: __bify_gc_releaseWeak underflow!", line);
    }

    ref->weak_count--;
    if (ref->weak_count == 0) {
        gc_live_blocks--;
        free(ref);
    }
}

void __bify_gc_releaseStrong(void *ptr, int line) {
    if (ptr == NULL)
        return;

    ArcReference *ref = (ArcReference *)ptr;
    if (ref->strong_count == 0) {
        __bify_panic("ARC Double Free: __bify_gc_releaseStrong called on dead object!", line);
    }

    ref->strong_count--;
    if (ref->strong_count == 0) {
        gc_live_objects--;
        if (ref->vtable != NULL && ref->vtable[0] != NULL) {
            DestructorFunc dtor = (DestructorFunc)ref->vtable[0];
            dtor(ref);
        }

        __bify_gc_releaseWeak(ref, line);
    }
}

void *__bify_gc_upgradeWeak(void *ptr) {
    if (ptr == NULL)
        return NULL;

    ArcReference *ref = (ArcReference *)ptr;
    if (ref->strong_count == 0) {
        return NULL;
    }

    ref->strong_count++;
    return ref;
}
void *__bify_raw_alloc(size_t size) {
    if (size == 0) {
        return NULL;
    }
    void *ptr = malloc(size);
    if (ptr == NULL) {
        __bify_panic("Out of memory during __bify_raw_alloc", 0);
    }
    gc_live_blocks++;
    return ptr;
}

void __bify_raw_free(void *ptr) {
    if (ptr == NULL) {
        return;
    }
    gc_live_blocks--;
    free(ptr);
}
void __bify_array_grow(ArrayReference *array, int line) {
    if (array->len < array->cap) {
        return;
    }

    if (array->cap > SIZE_MAX / 2) {
        __bify_panic("array capacity overflow", line);
    }

    size_t newCap = array->cap == 0 ? 2 : array->cap * 2;

    if (newCap > SIZE_MAX / array->element_size) {
        __bify_panic("array allocation overflow", line);
    }

    int wasNull = (array->data == NULL);
    void *newData = realloc(array->data, newCap * array->element_size);

    if (newData == NULL) {
        __bify_panic("out of memory during __bify_array_grow", line);
    }

    if (wasNull) {
        gc_live_blocks++;
    }

    array->data = newData;
    array->cap = newCap;
}

void __bify_array_elem_retain(ArrayReference *array, void *slotPtr, int elemKind, int line) {
    if (elemKind == ARRAY_ELEM_NONE || array->base.vtable == NULL || array->base.vtable[2] == NULL) {
        return;
    }

    ArrayElemArcFunc retain = (ArrayElemArcFunc)array->base.vtable[2];
    if (elemKind == ARRAY_ELEM_ARC) {
        void *obj = *(void **)slotPtr;
        if (obj != NULL) {
            retain(obj, line);
        }
    } else if (elemKind == ARRAY_ELEM_UNION) {
        retain(slotPtr, line);
    }
}

void __bify_array_elem_release(ArrayReference *array, void *slotPtr, int elemKind, int line) {
    if (elemKind == ARRAY_ELEM_NONE || array->base.vtable == NULL || array->base.vtable[3] == NULL) {
        return;
    }

    ArrayElemArcFunc release = (ArrayElemArcFunc)array->base.vtable[3];
    if (elemKind == ARRAY_ELEM_ARC) {
        void *obj = *(void **)slotPtr;
        if (obj != NULL) {
            release(obj, line);
        }
    } else if (elemKind == ARRAY_ELEM_UNION) {
        release(slotPtr, line);
    }
}

void __bify_array_add(ArrayReference *array, void *itemPtr, int elemKind, int line) {
    if (array == NULL) {
        __bify_panic("null pointer array reference", line);
    }
    if (itemPtr == NULL) {
        __bify_panic("null pointer array item", line);
    }
    __bify_array_elem_retain(array, itemPtr, elemKind, line);
    __bify_array_grow(array, line);
    memcpy(ARRAY_SLOT_PTR(array, array->len), itemPtr, array->element_size);
    array->len++;
}

void __bify_array_insert(ArrayReference *array, void *itemPtr, size_t index, int elemKind, int line) {
    if (array == NULL) {
        __bify_panic("null pointer array reference", line);
    }
    if (itemPtr == NULL) {
        __bify_panic("null pointer array item", line);
    }
    if (index > array->len) {
        __bify_panic("array index out of bounds", line);
    }
    __bify_array_elem_retain(array, itemPtr, elemKind, line);
    __bify_array_grow(array, line);
    if (index < array->len) {
        memmove(ARRAY_SLOT_PTR(array, index + 1), ARRAY_SLOT_PTR(array, index),
                (array->len - index) * array->element_size);
    }
    memcpy(ARRAY_SLOT_PTR(array, index), itemPtr, array->element_size);
    array->len++;
}

void __bify_array_remove(ArrayReference *array, size_t index, int elemKind, int line) {
    if (array == NULL) {
        __bify_panic("null pointer array reference", line);
    }
    if (index >= array->len) {
        __bify_panic("array index out of bounds", line);
    }
    __bify_array_elem_release(array, ARRAY_SLOT_PTR(array, index), elemKind, line);
    if (index + 1 < array->len) {
        memmove(ARRAY_SLOT_PTR(array, index), ARRAY_SLOT_PTR(array, index + 1),
                (array->len - index - 1) * array->element_size);
    }
    array->len--;
}

ArrayReference *__bify_array_slice(ArrayReference *array, size_t start, size_t end, int elemKind, int line) {
    if (array == NULL) {
        __bify_panic("null pointer array reference", line);
    }
    if (start > end || end > array->len) {
        __bify_panic("array slice out of bounds", line);
    }

    size_t newLen = end - start;

    size_t newCap = newLen * 2;

    ArrayReference *slice = __bify_gc_alloc(sizeof(ArrayReference), array->base.vtable, line);
    slice->len = newLen;
    slice->cap = newCap;
    slice->element_size = array->element_size;
    slice->data = newCap > 0 ? __bify_raw_alloc(newCap * array->element_size) : NULL;

    if (newLen > 0) {
        memcpy(slice->data, ARRAY_SLOT_PTR(array, start), newLen * array->element_size);
        if (elemKind != ARRAY_ELEM_NONE) {
            for (size_t i = 0; i < newLen; i++) {
                __bify_array_elem_retain(slice, ARRAY_SLOT_PTR(slice, i), elemKind, line);
            }
        }
    }

    return slice;
}
