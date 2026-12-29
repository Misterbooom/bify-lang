# BifyLang

[![CI](https://github.com/Misterbooom/BoomifyCS/actions/workflows/ci.yml/badge.svg)](https://github.com/Misterbooom/BoomifyCS/actions/workflows/ci.yml)
![LLVM 23.1](https://img.shields.io/badge/llvm-23.1-blue.svg)
![.NET 8.0](https://img.shields.io/badge/.net-8.0-512bd4.svg)
![Platform](https://img.shields.io/badge/linux-x86__64-lightgrey.svg)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Statically typed language that compiles to Linux x86_64 binaries with LLVM 23, `clang`, and automatic reference counting (ARC).

## Features

- Primitives (`i8`..`i64`, `u8`..`u64`, `float`, `double`, `bool`, `string`, `void`, `null`), untyped `ptr`, typed `T*`, `ref val` / `ref mut`
- Classes with single inheritance, `virtual` / `override`, `abstract` / `final` / `static`, ctors/dtors, `public` / `protected` / `private`, static fields, `is` / `as`
- Stack-allocated `struct` values (`new Vec2(x: 3, y: 4)`) with methods and C-compatible layout
- Tagged unions (`A | B`) with `switch` pattern matching (`case Box as b`) and ARC on reference variants
- Growable `T[]` arrays (primitives, structs, classes, unions) with `.len`, `.cap`, `.raw`, `.add()`, `.insert()`, `.remove()`, `.slice(start, end)`
- Deterministic ARC with `weak` refs, line-numbered panics (null deref, div by zero, out-of-bounds), exit leak check (`BIFY_LEAK_CHECK=1`)
- C FFI via `extern func` (by-value structs, variadics like `printf`), pointer math in `unsafe { ... }`, `.o` and library linking
- File and stdlib imports (`import "./file.bify";`, `import "std/io";`)

## Build & Run

Requires .NET 8 SDK and `clang` on Linux x86_64.

```bash
dotnet build
dotnet run -- Examples/hello.bify --exec
dotnet test
```

Set `BIFY_LEAK_CHECK=1` to check for leaked objects or array buffers on exit (prints live counts to `stderr` and exits with `99` on leak). `dotnet test` enables this automatically.

```bash
BIFY_LEAK_CHECK=1 ./Examples/hello.out
```

## CLI

```bash
dotnet run -- <file.bify> [options]
```

| Flag | Description |
|---|---|
| `-o`, `--output <path>` | Output binary (`.out` or no ext), object (`.o`), or LLVM IR (`.ir`) |
| `-e`, `--exec` | Run binary after compiling |
| `-l`, `--link <file.o ...>` | Link extra `.o` files or libraries |
| `-L`, `--lib-dir <dir ...>` | Add library search paths |
| `-O`, `--opt <level>` | `clang` optimization level (default: `2`) |
| `--sanitize <name ...>` | Enable `clang` sanitizers (`address`, `undefined`) |
| `-C`, `--clang-arg <arg ...>` | Pass extra flags to `clang` |
| `--emit-tokens`, `--emit-tokens-json` | Print lexer tokens |
| `--emit-ast`, `--emit-ast-json` | Print parsed AST |

## Examples

More in [`Examples/`](Examples): [`hello.bify`](Examples/hello.bify), [`calc.bify`](Examples/calc.bify), [`flappyBird/`](Examples/flappyBird) (raylib).

### Structs, classes, arrays, and `is` / `as`

[`Examples/hello.bify`](Examples/hello.bify):

```rust
struct Vec2 {
    val x: i32;
    val y: i32;

    public func dot(other: Vec2) -> i32 {
        return this.x * other.x + this.y * other.y;
    }
}

abstract class Shape {
    public abstract func area() -> i32;
}

final class Square : Shape {
    public mut side: i32;

    public constructor(side: i32) {
        this.side = side;
    }

    public override func area() -> i32 {
        return this.side * this.side;
    }
}

func main() -> i32 {
    val a = new Vec2(x: 3, y: 4);
    val b = new Vec2(x: 2, y: 5);

    mut shapes: Shape[] = [new Square(4), new Square(6)];
    shapes.add(new Square(2));

    mut totalArea: i32 = 0;
    for (mut i: i32 = 0; i < shapes.len; i++) {
        val s: Shape = shapes[i];
        if (s is Square) {
            val sq = s as Square;
            totalArea += sq.area();
        }
    }

    printf("dot=%d area=%d\n", a.dot(b), totalArea);
    return 0;
}
```

### Tagged unions

```rust
class Box {
    public mut v: i32;
    public constructor(v: i32) {
        this.v = v;
    }
}

func main() -> i32 {
    mut items: (Box | i32)[] = [new Box(10), 5];
    items.add(new Box(20));

    mut sum: i32 = 0;
    for (mut i: i32 = 0; i < items.len; i++) {
        switch (items[i]) {
            case Box as b { sum += b.v; }
            case i32 as n { sum += n; }
        }
    }

    printf("sum=%d\n", sum);
    return 0;
}
```

### `weak` references and `extern`

```rust
extern func gc_getLiveObjects() -> i64;
extern func gc_getLiveBlocks() -> i64;

class Node {
    public mut id: i32;
    public constructor(id: i32) {
        this.id = id;
    }
}

func main() -> i32 {
    weak mut w: Node = null;

    if (true) {
        val n = new Node(42);
        w = n;
        printf("value=%d\n", w.id);
    }

    // 'n' is dead (0 objects), 'w' still keeps the allocation block alive (1 block)
    unsafe {
        printf("objects=%lld blocks=%lld\n", gc_getLiveObjects(), gc_getLiveBlocks());
    }

    w = null;
    unsafe {
        printf("objects=%lld blocks=%lld\n", gc_getLiveObjects(), gc_getLiveBlocks());
    }
    return 0;
}
```

<details>
<summary>Generated LLVM IR example</summary>

`demo.bify`:

```rust
class Animal {
    public virtual func speak() -> i32 { return 1; }
}

class Dog : Animal {
    public override func speak() -> i32 { return 2; }
}

func main() -> i32 {
    val a: Animal = new Dog();
    weak val w: Animal = a;
    printf("%d\n", w.speak());
    return 0;
}
```

`dotnet run -- demo.bify -o demo.ir`:

```llvm
; ModuleID = 'main'
source_filename = "main"
target datalayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"

%TypeInfo = type { ptr, i32, i32 }
%Dog = type { ptr, i32, i32 }
%Animal = type { ptr, i32, i32 }

@.str = private constant [12 x i8] c"demo.Animal\00"
@demo.Animal.Type = internal constant %TypeInfo { ptr @.str, i32 1, i32 2 }
@demo.Animal.vtable = internal constant [3 x ptr] [ptr @demo.Animal_destructor, ptr @demo.Animal.Type, ptr @demo.Animal_speak]
@.str.1 = private constant [9 x i8] c"demo.Dog\00"
@demo.Dog.Type = internal constant %TypeInfo { ptr @.str.1, i32 2, i32 2 }
@demo.Dog.vtable = internal constant [3 x ptr] [ptr @demo.Dog_destructor, ptr @demo.Dog.Type, ptr @demo.Dog_speak]
@.str.2 = private constant [4 x i8] c"%d\0A\00"
@.panic_msg = private constant [25 x i8] c"null pointer dereference\00"

declare ptr @__bify_gc_alloc(i64, ptr)
declare void @__bify_gc_retainWeak(ptr)
declare void @__bify_gc_releaseStrong(ptr)
declare void @__bify_gc_releaseWeak(ptr)
declare ptr @__bify_gc_upgradeWeak(ptr)
declare void @__bify_panic(ptr, i32)
declare i32 @printf(ptr, ...)

define i32 @demo.main() {
entry:
  %w = alloca ptr, align 8
  %a = alloca ptr, align 8
  %inst_ptr = call ptr @__bify_gc_alloc(i64 ptrtoint (ptr getelementptr (%Dog, ptr null, i32 1) to i64), ptr @demo.Dog.vtable)
  call void @demo.Dog_constructor(ptr %inst_ptr)
  store ptr %inst_ptr, ptr %a, align 8
  %load_a = load ptr, ptr %a, align 8
  call void @__bify_gc_retainWeak(ptr %load_a)
  store ptr %load_a, ptr %w, align 8
  %this_ptr = load ptr, ptr %w, align 8
  %upgraded_ptr = call ptr @__bify_gc_upgradeWeak(ptr %this_ptr)
  %is_null = icmp eq ptr %upgraded_ptr, null
  br i1 %is_null, label %panic.null_ref, label %not_null

panic.null_ref:                                   ; preds = %entry
  call void @__bify_panic(ptr @.panic_msg, i32 12)
  unreachable

not_null:                                         ; preds = %entry
  %vptr_slot = getelementptr inbounds nuw %Animal, ptr %upgraded_ptr, i32 0, i32 0
  %vtable = load ptr, ptr %vptr_slot, align 8
  %slot_ptr = getelementptr ptr, ptr %vtable, i32 2
  %speak_fn = load ptr, ptr %slot_ptr, align 8
  %0 = call i32 %speak_fn(ptr %upgraded_ptr)
  %1 = call i32 (ptr, ...) @printf(ptr @.str.2, i32 %0)
  call void @__bify_gc_releaseStrong(ptr %upgraded_ptr)
  %cleanup_w = load ptr, ptr %w, align 8
  call void @__bify_gc_releaseWeak(ptr %cleanup_w)
  %cleanup_a = load ptr, ptr %a, align 8
  call void @__bify_gc_releaseStrong(ptr %cleanup_a)
  ret i32 0
}

define i32 @main() {
entry:
  call void @__init_statics()
  %exit_code = call i32 @demo.main()
  call void @__cleanup_statics()
  ret i32 %exit_code
}
```

</details>

## Syntax Highlighting

TextMate bundle for Rider and VS Code: [`tools/syntax/bify.tmbundle`](tools/syntax/README.md) (plus `BifyDark.icls` for Rider).

## License

[MIT](LICENSE)
