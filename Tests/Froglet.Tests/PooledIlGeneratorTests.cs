using System.Reflection;
using System.Reflection.Emit;
using Froglet.Compilation.Il;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Security (audit of 2026-11-25, F3 and mutant Q12): the generator that hands one instruction's temporaries on to the
/// next. A temporary taken up again starts at its default, as a new local does, and one used outside the instruction
/// that holds it is refused.
/// </summary>
public sealed class PooledIlGeneratorTests
{
    private static (TypeBuilder Type, MethodBuilder Method, PooledIlGenerator Il) Begin(Type returnType)
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("PooledIlGeneratorTests"), AssemblyBuilderAccess.RunAndCollect);
        TypeBuilder type = assembly.DefineDynamicModule("m").DefineType("T", TypeAttributes.Public | TypeAttributes.Class);
        MethodBuilder method = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, returnType, Type.EmptyTypes);
        return (type, method, new PooledIlGenerator(method.GetILGenerator()));
    }

    private static object? Run(TypeBuilder type) => type.CreateType()!.GetMethod("Run")!.Invoke(null, null);

    [Fact]
    public void ATemporaryTakenUpAgain_StartsAtItsDefault_AndIsTheSameLocal()
    {
        var (type, _, il) = Begin(typeof(long));
        il.BeginInstruction(0);
        LocalBuilder first = il.DeclareLocal(typeof(long));
        il.Emit(OpCodes.Ldc_I8, 41L);
        il.Emit(OpCodes.Stloc, first);

        il.BeginInstruction(1);
        LocalBuilder second = il.DeclareLocal(typeof(long));
        // Read before anything is written to it: a new local would hold 0, not the 41 the instruction before left.
        il.Emit(OpCodes.Ldloc, second);
        il.Emit(OpCodes.Ret);

        Assert.Same(first, second);
        Assert.Equal(1, il.LocalCount);
        Assert.Equal(0L, Run(type));
    }

    [Fact]
    public void AReferenceAndAStructTakenUpAgain_StartAtTheirDefaults()
    {
        var (type, _, il) = Begin(typeof(bool));
        il.BeginInstruction(0);
        LocalBuilder text = il.DeclareLocal(typeof(string));
        il.Emit(OpCodes.Ldstr, "left over");
        il.Emit(OpCodes.Stloc, text);
        LocalBuilder value = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Ldc_I8, 7L);
        il.Emit(OpCodes.Call, typeof(FletValue).GetMethod(nameof(FletValue.FromInteger), [typeof(long)])!);
        il.Emit(OpCodes.Stloc, value);

        il.BeginInstruction(1);
        LocalBuilder textAgain = il.DeclareLocal(typeof(string));
        LocalBuilder valueAgain = il.DeclareLocal(typeof(FletValue));
        // The string is null again, and the value is the default FletValue (whose kind is not Integer).
        il.Emit(OpCodes.Ldloc, textAgain);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Ldloca, valueAgain);
        il.Emit(OpCodes.Call, typeof(FletValue).GetProperty(nameof(FletValue.Kind))!.GetMethod!);
        il.Emit(OpCodes.Ldc_I4, (int)default(FletValue).Kind);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.And);
        il.Emit(OpCodes.Ret);

        Assert.Same(text, textAgain);
        Assert.Same(value, valueAgain);
        Assert.Equal(true, Run(type));
    }

    [Fact]
    public void TemporariesOfTheSameInstruction_AndOfDifferentTypes_AreNotShared()
    {
        var (_, _, il) = Begin(typeof(void));
        il.BeginInstruction(0);
        LocalBuilder a = il.DeclareLocal(typeof(long));
        LocalBuilder b = il.DeclareLocal(typeof(long));
        il.BeginInstruction(1);
        LocalBuilder c = il.DeclareLocal(typeof(double));
        LocalBuilder d = il.DeclareLocal(typeof(long));
        LocalBuilder e = il.DeclareLocal(typeof(long));
        LocalBuilder f = il.DeclareLocal(typeof(long));

        Assert.NotSame(a, b);
        Assert.NotSame(c, a);
        Assert.NotSame(c, b);
        Assert.Contains(d, new[] { a, b });
        Assert.Contains(e, new[] { a, b });
        Assert.NotSame(d, e);
        Assert.DoesNotContain(f, new[] { a, b });
        Assert.Equal(4, il.LocalCount);
    }

    [Fact]
    public void AFunctionsOwnLocals_AreNeverHandedOn()
    {
        var (_, _, il) = Begin(typeof(void));
        LocalBuilder own = il.DeclareLocal(typeof(long));     // before the first instruction
        il.BeginInstruction(0);
        il.Emit(OpCodes.Ldc_I8, 1L);
        il.Emit(OpCodes.Stloc, own);
        il.BeginInstruction(1);
        LocalBuilder temporary = il.DeclareLocal(typeof(long));
        il.Emit(OpCodes.Ldloc, own);                         // used by any instruction
        il.Emit(OpCodes.Stloc, temporary);

        Assert.NotSame(own, temporary);
    }

    [Fact]
    public void ATemporaryUsedOutsideItsInstruction_IsRefused()
    {
        var (_, _, il) = Begin(typeof(void));
        il.BeginInstruction(0);
        LocalBuilder temporary = il.DeclareLocal(typeof(long));
        il.Emit(OpCodes.Ldc_I8, 1L);
        il.Emit(OpCodes.Stloc, temporary);
        il.BeginInstruction(1);

        Assert.Throws<IlEmissionUnsupportedException>(() => il.Emit(OpCodes.Ldloc, temporary));
    }

    [Fact]
    public void TheBytesOfLocals_CountAValueStructAtItsLargest()
    {
        var (_, _, il) = Begin(typeof(void));
        il.DeclareLocal(typeof(long));
        il.DeclareLocal(typeof(string));
        long scalars = il.LocalBytes;
        il.DeclareLocal(typeof(FletValue));
        long withValue = il.LocalBytes;
        il.DeclareLocal(typeof(DateTimeOffset));   // any other value type stands for a generated struct

        Assert.Equal(16, scalars);
        Assert.Equal(16 + System.Runtime.CompilerServices.Unsafe.SizeOf<FletValue>(), withValue);
        Assert.Equal(withValue + IlStructAnalysis.MaximumValueStructFields * System.Runtime.CompilerServices.Unsafe.SizeOf<FletValue>(),
            il.LocalBytes);
    }
}
