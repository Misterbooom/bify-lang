# BifyLang (BoomifyCS) — AI Agent Rules & Compiler Invariants

## 1. WORKFLOW, SCOPE & COMMUNICATION
- **Stop-and-Ask Protocol:** HALT and output a short Architectural Proposal (max 10–15 lines: touched/new files + ABI/GEP/VTable/ARC impact) **only** before implementing a **new language feature** or **ABI/memory layout change** (struct indices, VTable slots, ARC header, symbol mangling, static lifecycle). Proceed directly without asking for bug fixes, tests, and refactors within a single subsystem.
- **Strict Scope Discipline:** Modify **only** the code required by the user's task. Never refactor, split, or merge existing files on your own initiative. If you spot unrelated bugs, warnings, or rule violations, leave them untouched and list them briefly at the end of your response.
- **Minimal Diffs & Scratch Hygiene:** Never rewrite entire files or reformat untouched lines. Never touch repo-root scratch files (`test.bify`, `testModule.bify`, `test.ir`, `test.out`, `bify.log`, `e.`) unless explicitly asked. Do not add new `BifyDebug.Log` or `Console.WriteLine` debug prints in compiler code.
- **Language & Links:** Reply concisely in the **same language the user wrote in** (e.g. English or Russian). Keep all code, identifiers, compiler error messages, and commit messages in **English**. Link referenced files and symbols using `[Name](file:///abs/path#L1-L10)`.
- **Git & Commits:** Never run state-changing git commands (`git commit`, `git push`, `git branch`, `git checkout`, `git reset`). At the end of a code/test task, suggest a short Conventional Commit message (`<type>(<scope>): <description>`, lowercase imperative, no trailing period, one entry per line; types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`; scopes: `lexer`, `ast`, `codegen`, `runtime`, `tests`, `docs`).

## 2. PIPELINE & KEY ENTRY POINTS
1. **CLI & Driver:** `Main.cs` -> `CompilationHelper.CompileFile` (`CodeGen/Core/CompilationHelper.cs`) -> `BifyCompiler.Compile` (`CodeGen/BifyCompiler.cs`).
2. **Lexer:** `MyLexer` (`Lexer/Lexer.cs`, `TokensConfig.cs`) -> `List<Token>` with 1-based line/column and `TokenType.POISON` recovery.
3. **AST Parser:** `AstTree` -> `TokenHandlerFactory` -> `Ast/Handlers/*` + `Ast/Validators/*` -> `AstModule` (`AstPoison` / `AstNode.IsPoison`).
4. **Imports & Type Layouts:** `CodeGenContext.GenerateModule` -> `ModulePoolCollector` (top-of-file `import` graph) -> `ModuleLayoutBuilder` (`StructLayoutBuilder` -> `ClassLayoutBuilder` -> `FunctionLayoutBuilder`).
5. **IR Emission & Statics:** `DeclarationDispatcher` -> `ClassGen` / `StructGen` / `FunctionGen` -> `StatementDispatcher` / `ExpressionDispatcher` -> `StaticLifeCycle` (`__init_statics` / `__cleanup_statics`, emitted **after** VTables and functions).
6. **Entry Wrapper & Native Link:** `BifyCompiler.EmitEntryPoint` renames `main` to `__bify_user_main` and wraps it with `__init_statics()` / `__cleanup_statics()`, verifies IR via `LLVM.VerifyModule`, emits `.o` via `LLVMTargetMachineRef`, and links with `clang` against `runtime.o` (compiled from `CodeGen/Core/Runtime/runtime.c` by MSBuild target `CompileRuntime`).

## 3. FILE ORGANIZATION, SEMA & C# CONVENTIONS
- **File Organization (`< 800` lines):** Leave the existing multi-file layout alone. Write **new** features in cohesive files grouped by pipeline stage/feature (**max `< 800` lines** per file) rather than scattering tiny 20-line helpers. Multiple closely related types/helpers may share a file using a file-scoped namespace (`namespace ...;`).
- **CodeGen-Time Sema Policy:** There is no separate `Sema` pass. Semantic checks live in `CodeGen/Core/Validators/` (`FlagChecker`, `VisibilityChecker`, `FunctionPathChecker`) and `*Gen`/resolver classes. **Always validate and call `Error`/`Fail` BEFORE emitting any `LLVMBuilder` instructions for a node** so invalid nodes never leave half-built IR.
- **CodeGen Classes:** Inherit handlers/emitters from `CodeGenBase(ctx)` (`public class FooGen(CodeGenContext ctx) : CodeGenBase(ctx)`). Always reference `_ctx` (never `ctx`) in methods to avoid `CS9107`/`CS9124`. Use `*Gen` class suffixes and `Emit<NodeName>` primary methods.
- **Scoped Hygiene:** Always wrap lexical scopes, loops, cross-module work, ARC temporaries, and branches in `IDisposable` `using` blocks: `_ctx.EnterScope()`, `_ctx.EnterLoop(...)`, `_ctx.EnterModule(...)`, `_ctx.HeapControl.BeginTempScope()`, `BranchScope`.

## 4. LLVM IR (OPAQUE POINTERS), ABI & ARC INVARIANTS
Target **LLVM 20+ / 23+ with Opaque Pointers (`ptr`)**:
- **Opaque Pointer APIs:** All pointers have type `ptr`. Never emit pointer-to-pointer `BuildBitCast`. Always use `BuildLoad2`, `BuildGEP2`, `BuildStructGEP2`, and `BuildCall2` with explicit pointee/struct/function `LLVMTypeRef`.
- **Class Instance Struct Layout:**
  - Slot `0`: `vptr` (`ptr` to VTable)
  - Slot `1`: `strong_count` (`i32`)
  - Slot `2`: `weak_count` (`i32`)
  - Slots `3..N`: Non-static parent fields in exact inheritance order, then non-static derived fields (no field shadowing; `DiagnosticKind.NAME`).
  - **Static Fields (`field.IsStatic`):** Emitted as internal LLVM globals (`NameMangler.GenerateStaticFieldName`) with `Index = -1`. Never mark `IsGlobalConstant = true` (`__init_statics` stores to them at runtime). Exclude static fields from `StructSetBody`, `ClassBuilder.InitFields`, and `EmitDestructorFieldCleanups`.
- **VTable & Method Dispatch:**
  - **VTable Slot `0`:** Always `destructor` (`DestructorSynthesizer.DestructorName`), invoked by `runtime.c` when `strong_count == 0`; releases own reference fields and chains to parent `destructor` (skipped on `static class`).
  - **VTable Slot `1`:** `TypeInfo` pointer (`{ ptr name, i32 minType, i32 maxType }`, DFS subtype interval used by O(1) `is` / `as` checks; `null` on `ArrayType`). Virtual methods occupy slots `2..N`.
  - **Virtual / Override (`method.VTableIndex >= 2`):** Load `vptr` at struct slot `0` -> `BuildGEP2` slot `VTableIndex` -> load fn `ptr` -> indirect `BuildCall2`.
  - **Non-Virtual Instance (`method.VTableIndex == -1`):** Direct `BuildCall2` to `NameMangler.GenerateMethodName` with `this` (`ptr`) at arg `0`.
  - **Static Method (`method.IsStatic`):** Direct `BuildCall2` to `method.FunctionValue` with **no** `this` parameter (`VTableIndex == -1`).
- **BasicBlock & Alloca Hygiene:** Never emit into a terminated block (`BranchIfUnterminated` / `IsTerminated()`). Allocate local variables in the entry block via `_ctx.BuildEntryAlloca(type, name)`.
- **ARC Lifetime (`HeapControl` & `Scope`):**
  - Use `BuildArcStoreInit` for initial variable/field writes (consumes tracked temp without extra retain) and `BuildArcAssign` for reassignments (releases old reference first).
  - Wrap expressions producing temporary `ClassType` values (`new`, calls, `gc_upgradeWeak`) in `using (_ctx.HeapControl.BeginTempScope())`.
  - Before `return`, `break`, or `continue`, call `_ctx.ReleaseScopesUpTo(...)` (retaining/consuming return value prior to releasing locals).
- **Name Mangling (`NameMangler`):** Never concatenate symbol strings manually—use `GenerateTypeName`, `GenerateMethodName`, `GenerateFunctionName`, `GenerateVTable`, and `GenerateStaticFieldName`. Only `main.main` starts as `main`.

## 5. BIFY SYNTAX, DIAGNOSTICS & POISON RECOVERY
- **Bify Syntax Rules (Important for Writing Tests):**
  - Constructors and destructors omit `func`: `public constructor(...) {}` and `public destructor() {}`.
  - `struct` instantiation requires named arguments: `new Point(x: 1, y: 2)`.
  - Default visibility: top-level `func`/`class`/`struct`, class fields/methods, and struct methods default to **`private`**; struct fields default to **`public`**.
- **Diagnostics Pipeline (`DiagnosticBag`):** Shared across Lexer -> AST -> CodeGen (and imports). Never verify IR or link binaries when `Diagnostics.HasErrors` is true; print once via `ErrorFormatter.PrintDiagnostics`.
  - `Error(msg, kind, node)`: records `Diagnostic` and continues.
  - `Fail(msg, kind, node)` (`[DoesNotReturn]`): records `Diagnostic` and throws `BifyCompilationException` to unwind to the nearest recovery boundary.
  - `AbortPoison()` (`[DoesNotReturn]`): throws poison `BifyCompilationException` (`IsPoisonAbort == true`) **without** recording a duplicate diagnostic when touching an already-poisoned token, AST node, symbol, field, or method (`DefinePoison` skips ARC cleanup in `Scope.ReleaseLocals`).
  - **`DiagnosticKind` (`Exceptions/Diagnostic.cs`):** `TYPE`, `SYNTAX`, `NAME`, `CAST`, `ARITHMETIC`, `OVERFLOW`, `IMPORT`, `CIRCULAR_INHERITANCE`, `ATTRIBUTE` (used for all flag, member-lookup, and visibility/access errors), `ABSTRACT_METHOD_NOT_IMPLEMENTED`, `CANNOT_INSTANTIATE_ABSTRACT_CLASS`, `CANNOT_INSTANTIATE_STATIC_CLASS`, `UNKNOWN`.
- **Zig-Style Error Messages:** Terse, single-clause, lowercase start, no trailing `.`/`!`, no contractions (`cannot`), wrap names/types/operators/flags in `'single quotes'` (`undeclared identifier '...'`, `unknown type '...'`, `no member '...' in '...'`, `conflicting flags '...' and '...'`).

## 6. TESTING POLICY
- **Test Commands:** Always pass `--no-restore` (NuGet restore fails in sandbox):
  1. Targeted filter first: `dotnet test --no-restore --filter "FullyQualifiedName~<TestClassOrMethod>"`
  2. Full regression suite: `dotnet test --no-restore`
- **Required Coverage:** Every feature or bug fix requires tests in `BifyLang.Tests/`:
  - Runtime & ARC behavior: `NativeRunner.Run` / `AssertExecution`.
  - Compiler diagnostics: `AssertCompileError(code, DiagnosticKind.X)`.
  - ABI / struct / VTable / global changes: inspect compiled module via `Bify.Compile(code)`.
- **Red Test Rule:** When writing tests, if a test fails due to a compiler bug outside your task scope, **keep the failing test as-is and report it**—never delete or weaken assertions to force green tests. Fixing syntax/API mistakes in your own test code is fine.

## 7. KNOWN GAPS & TRAPS (UPDATE WHEN FIXED)
- **Opaque `ptr` Dereference:** Typed pointers (`T*`), pointer arithmetic, `ref` parameters, `extern` C FFI (with auto-generated struct ABI shims in `ShimGenerator`), and `unsafe { ... }` blocks are lowered; dereferencing or indexing an untyped opaque `ptr` directly without casting (`p as T*`) is rejected by design.
- **Parameter Allocas:** `FunctionBodyEmitter.BindParameters` emits parameter allocas directly at entry via `BuildAlloca` (and skips `BuildRetainStrong` on param `0` only when `isMethod && i == 0 && !isStatic`). All other locals must use `_ctx.BuildEntryAlloca` with `_ctx.FunctionEntry` set.
- **Test Harness Entry Wrapper & Leak Check:** `Bify.Compile(code)` runs `ctx.GenerateModule` without emitting the `main` wrapper; `NativeRunner.Run` explicitly calls `BifyCompiler.EmitEntryPoint` (so `__init_statics()` and `__cleanup_statics()` execute) and runs binaries with `BIFY_LEAK_CHECK=1` by default (exits with code `99` on ARC/buffer leak).
- **Mixed `ClassType.Fields` Dictionary:** `ClassType.Fields` stores **both** instance fields (`Index >= 3`) and static fields (`IsStatic == true`, `Index == -1`, `GlobalValue != default`). Any pass iterating `Fields` for instance layout, constructor init, or destructor cleanup must filter `!field.IsStatic`.