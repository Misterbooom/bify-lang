#nullable enable
using System.Diagnostics;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
[Category("E2E")]
public class AsAndIsExecutionTests : BifyTestBase
{
    private const string AnimalHierarchy = """
        class Vehicle {
            public mut wheels: i32 = 4;
            public constructor() {}
        }

        class Entity {
            public mut id: i32 = 1;
            public constructor() {}
            public virtual func code() -> i32 {
                return 10;
            }
        }

        class Animal : Entity {
            public constructor() {}
            public override func code() -> i32 {
                return 20;
            }
            public virtual func speak() -> i32 {
                return 100;
            }
        }

        class Dog : Animal {
            public mut collarId: i32 = 7;
            public constructor() {}
            public override func code() -> i32 {
                return 30;
            }
            public override func speak() -> i32 {
                return 200;
            }
            public func barkVolume() -> i32 {
                return collarId * 10;
            }
        }

        class Puppy : Dog {
            public constructor() {}
            public override func code() -> i32 {
                return 40;
            }
            public override func speak() -> i32 {
                return 300;
            }
        }

        class Cat : Animal {
            public constructor() {}
            public override func speak() -> i32 {
                return 400;
            }
        }
        """;

    // =========================================================================
    // 'as' Runtime Null Return & Class Hierarchy Matrix
    // =========================================================================

    [Test]
    public void E2E_As_NullVariableAndNullLiteral_ReturnNullWithoutCrash()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val empty: Animal = null;
            val d1: Dog = empty as Dog;
            val d2: Dog = null as Dog;
            val e1: Entity = empty as Entity;
            println(d1 == null, " ", d2 == null, " ", e1 == null);
            return 0;
        }
        """;

        AssertExecution(code, "true true true");
    }

    [Test]
    public void E2E_As_WrongSubtypeSiblingAndUnrelatedClass_ReturnNull()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val baseOnly: Animal = new Animal();
            val catAsAnimal: Animal = new Cat();
            val vehicle: Vehicle = new Vehicle();

            val fromBase: Dog = baseOnly as Dog;
            val fromSibling: Dog = catAsAnimal as Dog;
            val fromUnrelated: Dog = vehicle as Dog;
            val backToVehicle: Vehicle = catAsAnimal as Vehicle;

            println(
                fromBase == null, " ",
                fromSibling == null, " ",
                fromUnrelated == null, " ",
                backToVehicle == null);
            return 0;
        }
        """;

        AssertExecution(code, "true true true true");
    }

    [Test]
    public void E2E_As_DeepHierarchy_SucceedsUpAndDownWithinActualType()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val ePuppy: Entity = new Puppy();
            val asEntity: Entity = ePuppy as Entity;
            val asAnimal: Animal = ePuppy as Animal;
            val asDog: Dog = ePuppy as Dog;
            val asPuppy: Puppy = ePuppy as Puppy;
            val asCat: Cat = ePuppy as Cat;

            val eAnimal: Entity = new Animal();
            val aAsEntity: Entity = eAnimal as Entity;
            val aAsAnimal: Animal = eAnimal as Animal;
            val aAsDog: Dog = eAnimal as Dog;
            val aAsPuppy: Puppy = eAnimal as Puppy;

            println(
                asEntity != null, " ", asAnimal != null, " ", asDog != null, " ", asPuppy != null, " ", asCat == null,
                " | ",
                aAsEntity != null, " ", aAsAnimal != null, " ", aAsDog == null, " ", aAsPuppy == null);
            return 0;
        }
        """;

        AssertExecution(code, "true true true true true | true true true true");
    }

    [Test]
    public void E2E_As_AbstractBaseAndFinalSubclass_CastsAndDispatchesCorrectly()
    {
        string code = """
        abstract class Shape {
            public abstract func area() -> i32;
        }

        class Circle : Shape {
            public mut r: i32;
            public constructor(r: i32) {
                this.r = r;
            }
            public override func area() -> i32 {
                return r * r * 3;
            }
        }

        final class Square : Shape {
            public mut side: i32;
            public constructor(side: i32) {
                this.side = side;
            }
            public override func area() -> i32 {
                return side * side;
            }
        }

        func main() -> i32 {
            val s1: Shape = new Square(5);
            val s2: Shape = new Circle(4);

            val sqOk: Square = s1 as Square;
            val sqFail: Square = s2 as Square;
            val cOk: Circle = s2 as Circle;
            val up: Shape = sqOk as Shape;

            println(
                sqOk.area(), " ",
                sqFail == null, " ",
                cOk.area(), " ",
                up.area());
            return 0;
        }
        """;

        AssertExecution(code, "25 true 48 25");
    }

    // =========================================================================
    // Virtual Dispatch, Derived Fields & Pointer Identity After 'as'
    // =========================================================================

    [Test]
    public void E2E_As_VirtualMethodDispatch_InvokesMostDerivedOverride()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val e: Entity = new Puppy();
            val asDog: Dog = e as Dog;
            val asAnimal: Animal = asDog as Animal;

            // Even when statically typed as Dog or Animal, VTable must dispatch to Puppy overrides
            println(
                asDog.code(), " ",
                asDog.speak(), " ",
                asAnimal.code(), " ",
                asAnimal.speak());
            return 0;
        }
        """;

        AssertExecution(code, "40 300 40 300");
    }

    [Test]
    public void E2E_As_DerivedFieldsAndNonVirtualMethods_PreserveObjectIdentity()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val dog: Dog = new Dog();
            val asEntity: Entity = dog as Entity;
            val recovered: Dog = asEntity as Dog;

            recovered.id = 55;
            recovered.collarId = 9;

            // Mutation via downcast reference must be visible on original reference
            println(
                dog.id, " ",
                dog.collarId, " ",
                recovered.barkVolume(), " ",
                asEntity.id);
            return 0;
        }
        """;

        AssertExecution(code, "55 9 90 55");
    }

    [Test]
    public void E2E_As_DereferencingFailedCastResult_PanicsWithNullDereference()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val a: Animal = new Cat();
            val d: Dog = a as Dog;
            val sound: i32 = d.speak();
            return sound;
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Expected panic exit code 1. Stdout: {result.Stdout}\nStderr: {result.Stderr}");
        Assert.That(result.Stderr, Does.Contain("null pointer dereference"));
    }

    // =========================================================================
    // 'is' Runtime Boolean Semantics & Guarded Downcast
    // =========================================================================

    [Test]
    public void E2E_Is_TruthTableAcrossNullSubclassesSiblingsAndUnrelated()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val eNull: Entity = null;
            val ePuppy: Entity = new Puppy();
            val eCat: Entity = new Cat();
            val v: Vehicle = new Vehicle();

            println(
                eNull is Entity, " ", eNull is Dog, " | ",
                ePuppy is Entity, " ", ePuppy is Animal, " ", ePuppy is Dog, " ", ePuppy is Puppy, " ", ePuppy is Cat, " | ",
                eCat is Animal, " ", eCat is Cat, " ", eCat is Dog, " | ",
                v is Vehicle, " ", v is Entity);
            return 0;
        }
        """;

        AssertExecution(code, "false false | true true true true false | true true false | true false");
    }

    [Test]
    public void E2E_Is_GuardedDowncastInPolymorphicArrayLoop()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            val a0: Animal = new Dog();
            val a1: Animal = new Cat();
            val a2: Animal = null;
            val a3: Animal = new Puppy();
            val items: Animal[] = [a0, a1, a2, a3];
            mut dogSum: i32 = 0;
            mut catSum: i32 = 0;
            mut nullCount: i32 = 0;

            for (mut i: i32 = 0; i < 4; i++) {
                val item: Animal = items[i];
                if (item is Dog) {
                    val d: Dog = item as Dog;
                    dogSum += d.speak();
                } else if (item is Cat) {
                    val c: Cat = item as Cat;
                    catSum += c.speak();
                } else {
                    nullCount++;
                }
            }

            println(dogSum, " ", catSum, " ", nullCount);
            return 0;
        }
        """;

        AssertExecution(code, "500 400 1");
    }

    [Test]
    public void E2E_IsAndAs_PrecedenceWithLogicalNotAndMemberAccess()
    {
        string code = AnimalHierarchy + """
        class Kennel {
            public mut pet: Animal;
            public constructor(p: Animal) {
                this.pet = p;
            }
        }

        func main() -> i32 {
            val k: Kennel = new Kennel(new Puppy());
            val ok1: bool = k.pet is Animal && !(k.pet is Cat);
            val ok2: bool = k.pet is Cat || k.pet is Dog;
            val ok3: bool = (k.pet is Puppy) == true;
            val chained: Dog = (k.pet as Entity) as Dog;
            println(ok1, " ", ok2, " ", ok3, " ", chained.speak());
            return 0;
        }
        """;

        AssertExecution(code, "true true true 300");
    }

    // =========================================================================
    // ARC Lifetime, Destructors & Weak References
    // =========================================================================

    [Test]
    public void E2E_As_ArcLifetime_SuccessfulAndFailedCastsDestroyExactlyOnce()
    {
        string code = """
        class TrackedBase {
            public static mut dtorCount: i32 = 0;
            public mut id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            public destructor() {
                TrackedBase.dtorCount += 1;
            }
            public virtual func value() -> i32 {
                return id;
            }
        }

        class TrackedDog : TrackedBase {
            public constructor(id: i32) {
                this.id = id;
            }
            public override func value() -> i32 {
                return id * 2;
            }
        }

        class TrackedCat : TrackedBase {
            public constructor(id: i32) {
                this.id = id;
            }
        }

        func testSuccessScope() -> i32 {
            mut b: TrackedBase = new TrackedDog(21);
            val d: TrackedDog = b as TrackedDog;
            b = null;
            // Object must still be alive because 'd' retains a strong reference
            return d.value();
        }

        func testFailureScope() -> i32 {
            val b: TrackedBase = new TrackedCat(5);
            val d: TrackedDog = b as TrackedDog;
            if (d == null) {
                return 1;
            }
            return 0;
        }

        func main() -> i32 {
            val r1: i32 = testSuccessScope();
            val c1: i32 = TrackedBase.dtorCount;
            val r2: i32 = testFailureScope();
            val c2: i32 = TrackedBase.dtorCount;
            println(r1, " ", c1, " ", r2, " ", c2);
            return 0;
        }
        """;

        AssertExecution(code, "42 1 1 2");
    }

    [Test]
    public void E2E_AsAndIs_TemporaryRValuesAndReturnedCast_ReleaseWithoutLeakOrDoubleFree()
    {
        string code = """
        class CounterBase {
            public static mut destroyed: i32 = 0;
            public constructor() {}
            public destructor() {
                CounterBase.destroyed += 1;
            }
            public virtual func tag() -> i32 {
                return 1;
            }
        }

        class CounterDog : CounterBase {
            public constructor() {}
            public override func tag() -> i32 {
                return 7;
            }
        }

        class CounterCat : CounterBase {
            public constructor() {}
        }

        func makeDogAsBase() -> CounterBase {
            return new CounterDog();
        }

        func makeCatAsBase() -> CounterBase {
            return new CounterCat();
        }

        func tryReturnDog(b: CounterBase) -> CounterDog {
            return b as CounterDog;
        }

        func runTempChecks() -> i32 {
            val t1: bool = makeDogAsBase() is CounterDog;
            val t2: bool = makeCatAsBase() is CounterDog;
            val t3: bool = (makeDogAsBase() as CounterDog) != null;
            val t4: bool = (makeCatAsBase() as CounterDog) == null;
            val returnedOk: CounterDog = tryReturnDog(new CounterDog());
            val returnedNull: CounterDog = tryReturnDog(new CounterCat());
            if (t1 && !t2 && t3 && t4 && returnedOk != null && returnedNull == null) {
                return returnedOk.tag();
            }
            return 0;
        }

        func main() -> i32 {
            val res: i32 = runTempChecks();
            println(res, " ", CounterBase.destroyed);
            return 0;
        }
        """;

        AssertExecution(code, "7 6");
    }

    [Test]
    public void E2E_AsAndIs_WeakReference_AliveVsExpired()
    {
        string code = AnimalHierarchy + """
        func main() -> i32 {
            mut strong: Animal = new Puppy();
            weak val w: Animal = strong;

            val aliveIsDog: bool = w is Dog;
            val aliveDog: Dog = w as Dog;
            val aliveSpeak: i32 = aliveDog.speak();

            // Clear all strong references so weak ref expires
            strong = null;

            val deadAfterLocal: bool = aliveDog != null;
            println(aliveIsDog, " ", aliveSpeak, " ", deadAfterLocal);
            return 0;
        }
        """;

        AssertExecution(code, "true 300 true");

        string expiredCode = AnimalHierarchy + """
        func checkExpired() -> i32 {
            mut strong: Animal = new Dog();
            weak val w: Animal = strong;
            val beforeIs: bool = w is Dog;
            strong = null;
            val afterIs: bool = w is Dog;
            val afterAs: Dog = w as Dog;
            println(beforeIs, " ", afterIs, " ", afterAs == null);
            return 0;
        }

        func main() -> i32 {
            return checkExpired();
        }
        """;

        AssertExecution(expiredCode, "true false true");
    }

    // =========================================================================
    // Primitives, Pointers & Cross-Module 'as' / 'is' E2E
    // =========================================================================

    [Test]
    public void E2E_As_PrimitiveNumericAndBoolConversions()
    {
        string code = """
        func main() -> i32 {
            val pos: i32 = 3.9 as i32;
            val neg: i32 = -3.9 as i32;
            val wrap: u8 = 258 as u8;
            val big: i64 = 65;
            val narrowed: i8 = big as i8;
            val fZero: bool = 0.0 as bool;
            val fNonZero: bool = 2.5 as bool;
            val bToI32: i32 = fNonZero as i32;
            println(
                pos, " ", neg, " ", wrap as i32, " ", narrowed as i32, " ", fZero, " ", fNonZero, " ", bToI32);
            return 0;
        }
        """;

        AssertExecution(code, "3 -3 2 65 false true 1");
    }

    [Test]
    public void E2E_As_PointerCastRoundTripInUnsafe()
    {
        string code = """
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            val nullPtr: i32* = null as i32*;
            unsafe {
                val raw: ptr = arr.raw as ptr;
                val typed: i32* = raw as i32*;
                typed[1] = 77;
                println(typed[0], " ", arr[1], " ", nullPtr == null);
            }
            return 0;
        }
        """;

        AssertExecution(code, "10 77 true");
    }

    [Test]
    public void E2E_AsAndIs_CrossModuleQualifiedTypes_ExecutesCorrectly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "shapes.bify"), """
            public class Shape {
                public constructor() {}
                public virtual func id() -> i32 {
                    return 1;
                }
            }

            public class Circle : Shape {
                public mut radius: i32;
                public constructor(r: i32) {
                    this.radius = r;
                }
                public override func id() -> i32 {
                    return radius * 10;
                }
            }

            public class Rect : Shape {
                public constructor() {}
                public override func id() -> i32 {
                    return 99;
                }
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./shapes.bify";

            func main() -> i32 {
                val s1: shapes.Shape = new shapes.Circle(4);
                val s2: shapes.Shape = new shapes.Rect();
                val isC1: bool = s1 is shapes.Circle;
                val isC2: bool = s2 is shapes.Circle;
                val c1: shapes.Circle = s1 as shapes.Circle;
                val c2: shapes.Circle = s2 as shapes.Circle;
                println(isC1, " ", isC2, " ", c1.id(), " ", c2 == null);
                return 0;
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = outFile,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.That(process, Is.Not.Null);
            string stdout = process!.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);
            Assert.That(process.ExitCode, Is.EqualTo(0), $"Stderr: {stderr}");
            Assert.That(stdout.Trim(), Is.EqualTo("true false 40 true"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}
