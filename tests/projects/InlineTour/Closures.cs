/// <summary>Functions inside of functions, whose texts use the variables around them. In a local function C# takes no such variable for assigned, whatever is in it: it checks that where the function is called.</summary>
internal static class Closures
{
    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    /// <returns>A task that ends when the asynchronous one has ended.</returns>
    public static async Task Run(Action<string, object?, object?> check)
    {
        check("a local function reads a variable from outside, by its name", Reads(40), 42);
        check("... and in a hole", ReadsHole(40), 42);
        check("... and in a value", Value(40), 42);
        check("a local function changes a variable from outside, by its name", Changes(40), 42);
        check("... and in a hole", ChangesHole(40), 42);
        check("... and ends with a ret", ChangesAndReturns(40), 42);
        check("... again and again", Loop(5), 20);
        check("... on one of two ways only", (Sometimes(0), Sometimes(1)), (7, 5));
        check("... and calls itself", Recursion(6), 21);
        check("a variable that only the text of a local function sets", OnlySet(), 5);
        check("a local function in a local function", Nested(40), 43);
        check("a lambda in a local function", LambdaInside(40), 43);
        check("a local function in a lambda", InsideLambda(40), 43);
        check("a parameter from outside", (Parameter(40), ParameterChanged(40)), (80, 82));
        check("the variable of a foreach from outside", Each([1, 2, 3]), 6);
        check("variables from outside that a condition has made", (Out("2"), Pattern(2)), (42, 42));
        check("a variable from outside that gets its value later", Later(40), 42);
        check("a variable from outside that changes between two calls", Between(40), 93);
        check("small and large variables from outside", (Bool(true), Bool(false), Byte(40), Long(1)), (2, 5, 42, 0x1_0000_0001L));
        check("floating point and a pointer from outside", (Double(40), Pointer(40)), (42.0, 42));
        check("a variable of the local function itself", Own(40), 42);
        check("a local function in a generic method, and in a constructor", (Generic("ab", 40), new Holder(40).Got), (42, 42));
        check("a parameter of the class itself, in a method and in a local function", (new Primary(2).Add(40), new Primary(2).AddInside(40)), (42, 42));
        check("a local function that is an iterator", Iterator(40), 42);
        check("a local function that is asynchronous", await Later2(40), 42);
        check("variables that only lend a register to the text, and have no value", (Scratch(7), ScratchSmall(7), ScratchReal(9)), (21, true, 3.0));
    }

    /// <summary>The text reads a variable.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Reads(int a)
    {
        int two = 2;
        return Add(a);
        int Add(int x) { asm = "add x, two"; return x; }
    }

    /// <summary>The same with holes.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int ReadsHole(int a)
    {
        int two = 2;
        return Add(a);
        int Add(int x) { asm = $"add {x}, {two}"; return x; }
    }

    /// <summary>The same as an expression.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Value(int a)
    {
        int two = 2;
        return Add(a);
        int Add(int x) => asm["lea eax, [x + two]"] ?? x + two;
    }

    /// <summary>The text changes a variable, twice.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Changes(int a)
    {
        int sum = 0;
        Add(a);
        Add(2);
        return sum;
        void Add(int x) { asm = "add sum, x"; }
    }

    /// <summary>The same with holes.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int ChangesHole(int a)
    {
        int sum = 0;
        Add(a);
        Add(2);
        return sum;
        void Add(int x) { asm = $"add {sum}, {x}"; }
    }

    /// <summary>The local function ends in its text, and the change has to be there all the same.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int ChangesAndReturns(int a)
    {
        int sum = 0;
        Add(a);
        Add(2);
        return sum;
        void Add(int x) { asm = "add sum, x; ret"; }
    }

    /// <summary>Two variables, one of them changed.</summary><param name="n">How often.</param><returns>Four times that.</returns>
    private static int Loop(int n)
    {
        int step = 4, sum = 0;
        for (int i = 0; i < n; i++) Add();
        return sum;
        void Add() { asm = "add sum, step"; }
    }

    /// <summary>A text that changes the variable on one way and leaves it alone on the other.</summary><param name="way">0 to leave it alone.</param><returns>7, or 5.</returns>
    private static int Sometimes(int way)
    {
        int r = 7;
        Set();
        return r;
        void Set() { asm = "test way, way; jz .end; mov r, 5; .end:"; }
    }

    /// <summary>A local function that calls itself.</summary><param name="n">Where to begin.</param><returns>The sum of the numbers up to there.</returns>
    private static int Recursion(int n)
    {
        int sum = 0;
        Down(n);
        return sum;
        void Down(int x)
        {
            if (x == 0) return;
            asm = "add sum, x";
            Down(x - 1);
        }
    }

    /// <summary>The text does not look at what was in the variable.</summary><returns>5.</returns>
    private static int OnlySet()
    {
        int r = 0;
        Set();
        return r;
        void Set() { asm = "mov r, 5"; }
    }

    /// <summary>Variables from one and from two functions further out.</summary><param name="a">Any number.</param><returns>Three more.</returns>
    private static int Nested(int a)
    {
        int one = 1;
        return Outer(a);
        int Outer(int x)
        {
            int two = 2;
            return Inner(x);
            int Inner(int y) { asm = "add y, one; add y, two"; return y; }
        }
    }

    /// <summary>The same with a lambda inside.</summary><param name="a">Any number.</param><returns>Three more.</returns>
    private static int LambdaInside(int a)
    {
        int one = 1;
        return Outer(a);
        int Outer(int x)
        {
            int two = 2;
            Func<int, int> inner = y => { asm = "add y, one; add y, two"; return y; };
            return inner(x);
        }
    }

    /// <summary>The same with a lambda outside.</summary><param name="a">Any number.</param><returns>Three more.</returns>
    private static int InsideLambda(int a)
    {
        int one = 1;
        Func<int, int> outer = x =>
        {
            int two = 2;
            return Inner(x);
            int Inner(int y) { asm = "add y, one; add y, two"; return y; }
        };
        return outer(a);
    }

    /// <summary>A parameter always has a value.</summary><param name="a">Any number.</param><returns>Twice that.</returns>
    private static int Parameter(int a)
    {
        return Add(a);
        int Add(int x) { asm = "add x, a"; return x; }
    }

    /// <summary>The same with a parameter that gets another one.</summary><param name="a">Any number.</param><returns>Twice the next one.</returns>
    private static int ParameterChanged(int a)
    {
        a++;
        return Add(a);
        int Add(int x) { asm = "add x, a"; return x; }
    }

    /// <summary>Another variable in each round.</summary><param name="all">Numbers.</param><returns>Their sum.</returns>
    private static int Each(int[] all)
    {
        int sum = 0;
        foreach (int one in all)
        {
            Add();
            void Add() { asm = "add sum, one"; }
        }

        return sum;
    }

    /// <summary>A variable that a call fills.</summary><param name="text">A number.</param><returns>That and 40.</returns>
    private static int Out(string text)
    {
        int sum = 40;
        if (int.TryParse(text, out int got)) Add();
        return sum;
        void Add() { asm = "add sum, got"; }
    }

    /// <summary>A variable that a pattern fills.</summary><param name="some">A number.</param><returns>That and 40.</returns>
    private static int Pattern(object some)
    {
        int sum = 40;
        if (some is not int got) return 0;
        Add();
        return sum;
        void Add() { asm = "add sum, got"; }
    }

    /// <summary>A variable without a value where it is declared.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Later(int a)
    {
        int two;
        two = 2;
        return Add(a);
        int Add(int x) { asm = "add x, two"; return x; }
    }

    /// <summary>The text has to see what is in the variable now.</summary><param name="a">Any number.</param><returns>Twice that and 13.</returns>
    private static int Between(int a)
    {
        int more = 2, first = Add(a);
        more = 11;
        return first + Add(a);
        int Add(int x) { asm = "add x, more"; return x; }
    }

    /// <summary>A bool.</summary><param name="given">What the variable gets.</param><returns>2 for true and 5 for false.</returns>
    private static int Bool(bool given)
    {
        bool set = given;
        return Choose();
        int Choose()
        {
            int r = 5;
            asm = "test set, set; jz .end; mov r, 2; .end:";
            return r;
        }
    }

    /// <summary>A byte.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Byte(int a)
    {
        byte two = 2;
        return Add(a);
        int Add(int x) { asm = "movzx eax, two; add x, eax"; return x; }
    }

    /// <summary>A long.</summary><param name="a">Any number.</param><returns>2 to the 32nd more.</returns>
    private static long Long(long a)
    {
        long large = 1L << 32;
        return Add(a);
        long Add(long x) { asm = "add x, large"; return x; }
    }

    /// <summary>A double.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static double Double(double a)
    {
        double two = 2;
        return Add(a);
        double Add(double x) { asm = "addsd x, two"; return x; }
    }

    /// <summary>A pointer.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static unsafe int Pointer(int a)
    {
        int two = 2;
        int* p = &two;
        return Add(a);
        int Add(int x) { asm = "add x, [p]"; return x; }
    }

    /// <summary>Nothing from outside.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Own(int a)
    {
        return Add(a);
        static int Add(int x)
        {
            int two = 2;
            asm = "add x, two";
            return x;
        }
    }

    /// <summary>A method with a type of its caller's.</summary><typeparam name="T">Any type.</typeparam><param name="some">Anything.</param><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Generic<T>(T some, int a)
    {
        int two = some is null ? 0 : 2;
        return Add(a);
        int Add(int x) { asm = "add x, two"; return x; }
    }

    /// <summary>A class whose constructor has a local function.</summary>
    private sealed class Holder
    {
        /// <summary>What the constructor was given, and two more.</summary>
        public int Got { get; }

        /// <summary>The constructor.</summary><param name="a">Any number.</param>
        public Holder(int a)
        {
            int two = 2;
            Got = Add(a);
            int Add(int x) { asm = "add x, two"; return x; }
        }
    }

    /// <summary>A class whose parameter all of its methods can use.</summary><param name="two">What they add.</param>
    private sealed class Primary(int two)
    {
        /// <summary>A text in a method of the class.</summary><param name="a">Any number.</param><returns>That and the class's parameter.</returns>
        public int Add(int a) { asm = "add a, two"; return a; }

        /// <summary>The same in a local function.</summary><param name="a">Any number.</param><returns>That and the class's parameter.</returns>
        public int AddInside(int a)
        {
            return Inner(a);
            int Inner(int x) { asm = "add x, two"; return x; }
        }
    }

    /// <summary>A local function whose variables lie in an object.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static int Iterator(int a)
    {
        int two = 2, last = 0;
        foreach (int one in All()) last = one;
        return last;
        IEnumerable<int> All()
        {
            int x = a;
            asm = "add x, two";
            yield return x;
        }
    }

    /// <summary>The same with an asynchronous one.</summary><param name="a">Any number.</param><returns>Two more.</returns>
    private static async Task<int> Later2(int a)
    {
        int two = 2;
        return await Add(a);
        async Task<int> Add(int x)
        {
            await Task.Yield();
            asm = "add x, two";
            return x;
        }
    }

    /// <summary>The package finds a register for a variable that nobody else needs. The text writes it before it reads it, so C# need not give it a value.</summary><param name="a">Any number.</param><returns>Three times that.</returns>
    private static int Scratch(int a)
    {
        int sum = 0, three;
        asm = "imul three, a, 3; add sum, three";
        return sum;
    }

    /// <summary>The same with half a register, which keeps its other half.</summary><param name="a">Any number.</param><returns>Whether it is odd.</returns>
    private static bool ScratchSmall(int a)
    {
        bool answer = false, odd;
        asm = "test a, 1; setnz odd; mov answer, odd";
        return answer;
    }

    /// <summary>The same with floating point.</summary><param name="a">Any number.</param><returns>Its root.</returns>
    private static double ScratchReal(double a)
    {
        double answer = 0, root;
        asm = "sqrtsd root, a; movsd answer, root";
        return answer;
    }
}
