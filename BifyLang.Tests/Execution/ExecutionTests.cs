#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
[Category("E2E")]
public class ExecutionTests : BifyTestBase
{
    [Test]
    public void E2E_HelloWorldPrintf()
    {
        AssertExecution("""
        func main() -> i32 {
            printf("Hello %s\n", "Bify");
            return 0;
        }
        """, "Hello Bify");
    }

    [Test]
    public void E2E_ArithmeticAndVariables()
    {
        AssertExecution("""
        func main() -> i32 {
            val a: i32 = 10;
            val b: i32 = 25;
            val sum: i32 = a + b;
            printf("%d\n", sum);
            return 0;
        }
        """, "35");
    }

    [Test]
    public void E2E_ForLoopSum()
    {
        AssertExecution("""
        func main() -> i32 {
            mut sum: i32 = 0;
            for (mut i: i32 = 0; i < 100; i++) {
                sum += i;
            }
            printf("%d\n", sum);
            return 0;
        }
        """, "4950");
    }

    [Test]
    public void E2E_PascalCoefficients()
    {
        AssertExecution("""
        func pascal(row: i32, col: i32) -> i32 {
            mut result: i32 = 1;
            mut i: i32 = 1;
            while (i <= col) {
                val num: i32 = (row - i) + 1;
                result = (result * num) / i;
                i++;
            }
            return result;
        }

        func main() -> i32 {
            val p0: i32 = pascal(4, 0);
            val p2: i32 = pascal(4, 2);
            val p4: i32 = pascal(4, 4);
            printf("%d %d %d\n", p0, p2, p4);
            return 0;
        }
        """, "1 6 1");
    }

    [Test]
    public void E2E_SwitchBranching()
    {
        AssertExecution("""
        func evaluate(x: i32) -> i32 {
            switch (x) {
                case 1: { return 100; }
                case 2: { return 200; }
                default: { return 999; }
            }
        }

        func main() -> i32 {
            val r1: i32 = evaluate(1);
            val r2: i32 = evaluate(2);
            val r3: i32 = evaluate(5);
            printf("%d %d %d\n", r1, r2, r3);
            return 0;
        }
        """, "100 200 999");
    }

    [Test]
    public void E2E_ClassInstantiationAndMethodCall()
    {
        AssertExecution("""
        class Calculator {
            public mut multiplier: i32;
            public constructor(m: i32) {
                this.multiplier = m;
            }
            public func multiply(x: i32) -> i32 {
                return x * this.multiplier;
            }
        }

        func main() -> i32 {
            val calc: Calculator = new Calculator(7);
            val res: i32 = calc.multiply(6);
            printf("%d\n", res);
            return 0;
        }
        """, "42");
    }

    [Test]
    public void E2E_PolymorphicDispatchVirtualOverride()
    {
        AssertExecution("""
        class Animal {
            public virtual func speak() -> i32 {
                return 1;
            }
        }

        class Dog : Animal {
            public override func speak() -> i32 {
                return 2;
            }
        }

        func main() -> i32 {
            val a: Animal = new Dog();
            val sound: i32 = a.speak();
            printf("%d\n", sound);
            return 0;
        }
        """, "2");
    }

    [Test]
    public void E2E_WeakReferenceUpgradeAndAccess()
    {
        AssertExecution("""
        class Node {
            public mut value: i32;
            public constructor(v: i32) {
                this.value = v;
            }
            public func getValue() -> i32 {
                return this.value;
            }
        }

        func main() -> i32 {
            val strong: Node = new Node(99);
            weak val w: Node = strong;
            val recovered: Node = w;
            printf("%d %d\n", recovered.value, w.getValue());
            return 0;
        }
        """, "99 99");
    }
}
