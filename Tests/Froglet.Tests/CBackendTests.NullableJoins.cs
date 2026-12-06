using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CBackendTests
{
    /// <summary>
    /// An if or match expression whose branches are a class and <c>null</c>, either way round and nested, or a String
    /// read from a <c>String?</c> behind a null test and a typed String, joins two values the typed tiers hold in
    /// different representations. Each such function must compile as typed IL and as
    /// part of a C program (it was refused with FLETIL1305, so FLETC1503) and give the virtual machine's answers.
    /// </summary>
    [Fact]
    public void AClassOrNullFromAnIfOrMatchExpressionCompilesOnEveryTier()
    {
        const string source = """
            class Token {
                Int kind;
                init(kind: Int) { this.kind = kind; }
            }
            class Cursor {
                Int at;
                init() { this.at = 0; }
                fun next(): Token { this.at += 1; return Token(this.at * 10); }
            }
            fun kindOf(token: Token?): Int {
                if (token is Token found) { return found.kind; }
                return -1;
            }
            fun classOrNull(cursor: Cursor, take: Bool): Int {
                Token? token = if (take) cursor.next() else null;
                return kindOf(token);
            }
            fun nullOrClass(cursor: Cursor, skip: Bool): Int {
                Token? token = if (skip) null else cursor.next();
                return kindOf(token);
            }
            fun nestedInElse(cursor: Cursor, mode: Int): Int {
                Token? token = if (mode == 0) null else if (mode == 1) cursor.next() else null;
                return kindOf(token);
            }
            fun nestedInThen(cursor: Cursor, mode: Int): Int {
                Token? token = if (mode != 0) (if (mode == 1) cursor.next() else null) else cursor.next();
                return kindOf(token);
            }
            fun returned(cursor: Cursor, take: Bool): Token? {
                return if (take) cursor.next() else null;
            }
            fun smartCast(written: String?, inferred: String): String? {
                String? returnType = null;
                returnType = if (written != null) written else inferred;
                return returnType;
            }
            fun intOrNull(flag: Bool): Int? {
                return if (flag) 7 else null;
            }
            fun matched(cursor: Cursor, mode: Int): Int {
                Token? token = match (mode) { 0 => null, 1 => cursor.next(), _ => null };
                return kindOf(token);
            }
            fun matchedNullLast(cursor: Cursor, mode: Int): Int {
                Token? token = match (mode) { 1 => cursor.next(), _ => null };
                return kindOf(token);
            }
            var cursor = Cursor();
            print(classOrNull(cursor, true), classOrNull(cursor, false), nullOrClass(cursor, true),
                nullOrClass(cursor, false));
            print(nestedInElse(cursor, 0), nestedInElse(cursor, 1), nestedInElse(cursor, 2));
            print(nestedInThen(cursor, 0), nestedInThen(cursor, 1), nestedInThen(cursor, 2));
            print(kindOf(returned(cursor, true)), kindOf(returned(cursor, false)), intOrNull(true) ?? 0,
                intOrNull(false) ?? 0);
            print(smartCast(null, "Void") ?? "none", smartCast("Int", "Void") ?? "none");
            print(matched(cursor, 0), matched(cursor, 1), matched(cursor, 2), matchedNullLast(cursor, 1),
                matchedNullLast(cursor, 3), cursor.at);
            """;

        Assert.Equal("""
            10 -1 -1 20
            -1 30 -1
            40 50 -1
            60 -1 7 0
            Void Int
            -1 70 -1 80 -1 8
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));

        FletHost ilHost = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        BytecodeModule ilModule = FletCompilation.Create(source, "program.flet").Compile(ilHost).Module!;
        foreach (string function in (string[])["classOrNull", "nullOrClass", "nestedInElse", "nestedInThen", "returned",
                     "smartCast", "intOrNull", "matched", "matchedNullLast"])
        {
            FletIlCompilationResult il = new FletIlCompiler(ilModule, ilHost).CompileFunction(function);
            Assert.True(il.IsSuccess, $"{function}: {il.Reason}");
        }
        Assert.True(new FletIlCompiler(ilModule, ilHost).CompileModule().IsSuccess);
        // Natively a function taking a class compiles as part of a program (CompileFunction takes scalars only): the
        // program lowers every function its code reaches, so one refused join refuses it with FLETC1503.
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }
}
