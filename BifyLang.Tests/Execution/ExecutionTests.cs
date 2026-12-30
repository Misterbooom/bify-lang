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
            println("Hello ", "Bify");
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
            println(sum);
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
            println(sum);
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
            println(p0, " ", p2, " ", p4);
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
                case 1 { return 100; }
                case 2 { return 200; }
                default { return 999; }
            }
        }

        func main() -> i32 {
            val r1: i32 = evaluate(1);
            val r2: i32 = evaluate(2);
            val r3: i32 = evaluate(5);
            println(r1, " ", r2, " ", r3);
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
            println(res);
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
            println(sound);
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
            println(recovered.value, " ", w.getValue());
            return 0;
        }
        """, "99 99");
    }

    [Test]
    public void E2E_UnaryAssignmentVarsAndCalls()
    {
        AssertExecution("""
        func noop() {}
        func sub(a: i32, b: i32) -> i32 { return a - b; }
        func inc(x: i32) -> i32 { return x + 1; }
        func scale(x: float) -> float { return x * 2.0; }
        func mutateParam(mut a: i32) -> i32 {
            a += 5;
            return a;
        }

        func main() -> i32 {
            noop();
            val inferred = 42;
            val msg = "ok";
            mut flag = true;
            val negFlag: bool = !flag;
            val boolToInt: i32 = true;
            val intToBool: bool = 1;
            val f: float = 42;
            val d: double = f;

            mut x: i32 = 10;
            val preInc: i32 = ++x;
            val postInc: i32 = x++;
            val preDec: i32 = --x;
            val postDec: i32 = x--;
            x += 10;
            x -= 4;
            x *= 3;
            x /= 6;

            mut fv: float = 2.5;
            fv++;
            --fv;
            fv += 1.5;
            fv -= 0.5;
            fv *= 2.0;
            fv /= 2.0;
            val negX: i32 = -inferred;
            val scaled: float = scale(5);

            val res: i32 = sub(10, 3) + inc(inc(5)) + mutateParam(3);
            if (!negFlag && intToBool && d > 41.0 && scaled > 9.5 && fv > 3.4 && fv < 3.6) {
                println(msg, " ", negX, " ", boolToInt, " ", preInc, " ", postInc, " ", preDec, " ", postDec, " ", x, " ", res);
            }
            return 0;
        }
        """, "ok -42 1 11 11 11 11 8 22");
    }

    [Test]
    public void E2E_ControlFlowComprehensive()
    {
        AssertExecution("""
        func classify(x: i32) -> i32 {
            if (x > 10) {
                return 1;
            } else if (x > 5) {
                return 2;
            } else {
                return 3;
            }
        }

        func main() -> i32 {
            mut sum: i32 = 0;
            for (mut i: i32 = 0; i < 5; i++) {
                sum += i;
            }
            for (mut j: i32 = 0; j < 4; j++) {
                if (j == 2) { continue; }
                sum += j;
            }

            mut w: i32 = 0;
            mut wSum: i32 = 0;
            while (w < 10) {
                w++;
                if (w == 6) { break; }
                wSum += w;
            }

            mut nested: i32 = 0;
            for (mut r: i32 = 0; r < 3; r++) {
                for (mut c: i32 = 0; c < 3; c++) {
                    nested++;
                }
            }

            println(classify(20), " ", classify(7), " ", classify(1), " ", sum, " ", wSum, " ", nested);
            return 0;
        }
        """, "1 2 3 14 15 9");
    }

    [Test]
    public void E2E_SwitchTypesAndControlFlow()
    {
        AssertExecution("""
        func switchChar(c: i8) -> i32 {
            mut res: i32 = 0;
            switch (c) {
                case 65 { res = 1; }
                case 66 { res = 2; }
            }
            return res;
        }

        func switchFloat(x: float) -> i32 {
            switch (x) {
                case 1.5 { return 10; }
                case 2.5 { return 20; }
                default { return 30; }
            }
        }

        func switchDouble(d: double) -> i32 {
            mut res: i32 = 0;
            switch (d) {
                case 3.14 { res = 314; break; }
                default { res = -1; break; }
            }
            return res;
        }

        func main() -> i32 {
            mut hits: i32 = 0;
            mut i: i32 = 0;
            while (i < 6) {
                switch (i) {
                    case 2 { hits += 10; break; }
                    case 4 { hits += 100; break; }
                }
                i++;
            }
            println(switchChar(65 as i8), " ", switchChar(90 as i8), " ", switchFloat(2.5), " ", switchFloat(9.0), " ", switchDouble(3.14), " ", hits);
            return 0;
        }
        """, "1 0 20 30 314 110");
    }

    [Test]
    public void E2E_ClassFieldsInheritanceAndArc()
    {
        AssertExecution("""
        class Base {
            public mut a: i32 = 10;
            public val zeroed: i32;
            protected val secret: i32 = 7;

            public func baseVal() -> i32 {
                return this.a;
            }
        }

        class Mid : Base {
            public mut b: i32 = 20;
            public func sumBaseAndSecret() -> i32 {
                return this.baseVal() + secret;
            }
        }

        class Derived : Mid {
            public mut c: i32;
            public constructor(cv: i32) {
                this.c = cv;
            }
            public func total() -> i32 {
                return this.sumBaseAndSecret() + b + c + zeroed;
            }
        }

        func makeDerived(v: i32) -> Derived {
            val d: Derived = new Derived(v);
            return d;
        }

        func main() -> i32 {
            mut obj: Derived = makeDerived(5);
            obj.a = 15;
            val alias: Derived = obj;
            obj = makeDerived(100);
            println(alias.total(), " ", obj.total());
            return 0;
        }
        """, "47 137");
    }
}
