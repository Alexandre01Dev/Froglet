using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CBackendTests
{
    [Fact]
    public void LengthAndLengthUnitWorkNatively()
    {
        const string source = """
            var a: Length = 12px;
            var b: Length = 4px;
            print(a);
            print(a.value);
            print(a.unit);
            print(a + b);
            print(a - b);
            print(a * 2);
            print(a / 3);
            print(-b);
            print(a > b);
            print(a == 12px);
            print(typeOf(a));
            print(typeOf(a.unit));
            var dyn: Any = a;
            print(dyn is Length);
            print(dyn is LengthUnit);
            """;
        AssertVmAndNativeAgree(source,
            "12px\n12\npx\n16px\n8px\n24px\n4px\n-4px\ntrue\ntrue\nLength\nLengthUnit\ntrue\nfalse\nstatus ok");
    }

    [Fact]
    public void TypeIsListAndMapWorkNatively()
    {
        const string source = """
            var nums: Any = [1, 2, 3];
            var words: Any = ["a", "b"];
            var dict: Any = {"k": "v"};
            var num: Any = 42;
            print(nums is List);
            print(words is List);
            print(dict is Map);
            print(dict is List);
            print(num is List);
            print(num is Map);
            """;
        AssertVmAndNativeAgree(source, "true\ntrue\ntrue\nfalse\nfalse\nfalse\nstatus ok");
    }

    [Fact]
    public void BoxedEnumWithListClassAndFunctionPayloadsCompilesNatively()
    {
        const string source = """
            interface Provider {
                fun items(): List<String>
            }

            class StaticProvider : Provider {
                fun items(): List<String> {
                    return ["x", "y"];
                }
            }

            enum ArgKind {
                Fixed(List<String>),
                Dynamic(Provider),
                Computed(fun(String): List<String>)
            }

            fun describe(kind: ArgKind): Int {
                match (kind) {
                    ArgKind.Fixed(xs) -> { return xs.length; }
                    ArgKind.Dynamic(p) -> { return p.items().length; }
                    ArgKind.Computed(f) -> { return f("a").length; }
                }
            }

            print(describe(ArgKind.Fixed(["a", "b", "c"])));
            print(describe(ArgKind.Dynamic(StaticProvider())));
            print(describe(ArgKind.Computed(fun(s: String): List<String> { return [s]; })));
            """;
        AssertVmAndNativeAgree(source, "3\n2\n1\nstatus ok");
    }

    [Fact]
    public void ReferenceListTruncateAndResizeWorkNatively()
    {
        const string source = """
            var items: List<String> = ["a", "b", "c", "d"];
            items.truncate(2);
            print(items.join(","));
            items.resize(4, "z");
            print(items.join(","));
            items.resize(1, "q");
            print(items.join(","));
            """;
        AssertVmAndNativeAgree(source, "a,b\na,b,z,z\na\nstatus ok");
    }

    [Fact]
    public void DynamicMapIterationValueWorksNatively()
    {
        const string source = """
            fun dump(value: Any): String {
                if (value is Map) {
                    var out: List<String> = [];
                    for (k, v in value) {
                        out.add(str(k) + "=" + str(v));
                    }
                    return out.join(",");
                }
                return "";
            }

            var m: Map<String, Int> = {"a": 1, "b": 2};
            print(dump(m));
            """;
        AssertVmAndNativeAgree(source, "a=1,b=2\nstatus ok");
    }

    [Fact]
    public void DynamicMethodDispatchAcrossDifferentSignaturesWorksNatively()
    {
        const string source = """
            class WriterA {
                fun send(s: String): Void {
                    print("A:" + s);
                }
            }

            class WriterB {
                fun send(n: Int): Int {
                    return n * 10;
                }
            }

            fun noop(): Void { }
            noop();
            var a: WriterA = WriterA();
            var b: WriterB = WriterB();

            fun run(): Void {
                a.send("hi");
                print(b.send(4));
            }

            run();
            """;
        AssertVmAndNativeAgree(source, "A:hi\n40\nstatus ok");
    }

    [Fact]
    public void ClassNamedDocumentWorksInResultNatively()
    {
        const string source = """
            class Document {
                var title: String;
                init(title: String) {
                    this.title = title;
                }
            }

            fun makeDoc(ok: Bool): Result<Document, String> {
                if (ok) { return Ok(Document("hello")); }
                return Err("nope");
            }

            match (makeDoc(true)) {
                Ok(doc) => { print(doc.title); },
                Err(e) => { print("err:" + e); }
            }
            """;
        AssertVmAndNativeAgree(source, "hello\nstatus ok");
    }

    [Fact]
    public void DynamicStringMapListAndFutureDetachWorkNatively()
    {
        const string source = """
            async fun work(): Void { }
            fun runDynamic(s: Any, m: Any, xs: Any, f: Any): Void {
                print(s.startsWith("he"));
                print(s.endsWith("lo"));
                print(s.contains("ell"));
                print(s.substring(1, 3));
                print(m.containsKey("a"));
                print(m.containsKey("z"));
                print(xs.contains("b"));
                print(xs.join("-"));
                f.detach();
            }
            var m: Map<String, Int> = {"a": 1};
            var xs: List<String> = ["a", "b"];
            var f = work();
            runDynamic("hello", m, xs, f);
            """;
        AssertVmAndNativeAgree(source, "true\ntrue\ntrue\nell\ntrue\nfalse\ntrue\na-b\nstatus ok");
    }

    [Fact]
    public void DequeOfRecordInClassFieldWorksNatively()
    {
        const string source = """
            record Item { name: String, value: Int }
            class Queue {
                var items: Deque<Item>;
                init() {
                    this.items = Deque<Item>();
                }
                fun push(item: Item): Void {
                    this.items.pushBack(item);
                }
                fun popName(): String {
                    return this.items.popFront().name;
                }
            }
            var q = Queue();
            q.push(Item(name: "ok", value: 7));
            print(q.popName());
            """;
        AssertVmAndNativeAgree(source, "ok\nstatus ok");
    }
}
