using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Interop.Java;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Java from Froglet on the jvm target (Docs/froglet/java.md, "Java from Froglet"): <c>extern "java:"</c>, its JVM
/// descriptor and bytecode section, the stubs read from <c>javap</c>, and <c>import java</c>'s header rule (FLET4130).
/// The run on a JVM is Tools/FrogJava/scripts and Examples/FrogletJava/java-import.
/// </summary>
public sealed class JavaImportTests
{
    private static FletHost JvmHost() => new FletHostBuilder()
        .ForJvm()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static FletCompilationResult CompileJvm(string source) =>
        FletCompilation.Create(source, "<memory>").Compile(JvmHost());

    private static string Codes(FletCompilationResult result) =>
        string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Code).Distinct());

    [Fact]
    public void A_java_extern_without_descriptor_takes_its_own_types()
    {
        FletCompilationResult result = CompileJvm(
            "@target(jvm)\nextern \"java:java.lang.Math\" fun max(a: Int, b: Int): Int\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        FletExternFunction extern_ = Assert.Single(result.Module!.Externs);
        Assert.Equal(("java", "java.lang.Math", "max"), (extern_.ForeignLanguage, extern_.ForeignOwner, extern_.ForeignMethod));
        Assert.Null(extern_.ForeignDescriptor);
    }

    [Fact]
    public void A_descriptor_in_as_picks_a_narrower_overload()
    {
        FletCompilationResult result = CompileJvm(
            "@target(jvm)\nextern \"java:java.lang.Integer\" fun parse(text: String, radix: Int): Int " +
            "as \"parseInt(Ljava/lang/String;I)I\"\n" +
            "@target(jvm)\nextern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(I)I\"\n" +
            "@target(jvm)\nextern \"java:java.lang.Math\" fun absFloat(a: Float): Float as \"abs(D)D\"\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal(
            ["parseInt (Ljava/lang/String;I)I", "abs (I)I", "abs (D)D"],
            result.Module!.Externs.Select(extern_ => extern_.ForeignMethod + " " + extern_.ForeignDescriptor));
        Assert.Equal(3, result.Module.Externs.Select(extern_ => extern_.Symbol).Distinct().Count());
    }

    [Theory]
    [InlineData("extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(Q)I\"\n")]
    [InlineData("extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(D)D\"\n")]
    [InlineData("extern \"java:java.lang.Math\" fun abs(a: Int, b: Int): Int as \"abs(I)I\"\n")]
    [InlineData("extern \"java:1bad\" fun f(): Void\n")]
    public void A_descriptor_or_class_that_does_not_fit_is_FLET1853(string source)
    {
        Assert.Contains("FLET1853", Codes(CompileJvm("@target(jvm)\n" + source)));
    }

    [Fact]
    public void A_java_extern_belongs_to_the_jvm_program()
    {
        FletHost native = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult result = FletCompilation
            .Create("extern \"java:java.lang.Math\" fun max(a: Int, b: Int): Int\n", "<memory>")
            .Compile(native);
        Assert.Contains("FLET1859", Codes(result));
    }

    [Fact]
    public void Java_externs_travel_in_their_own_bytecode_section()
    {
        FletHost host = JvmHost();
        FletCompilationResult result = FletCompilation.Create(
            "@target(jvm)\nextern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(I)I\"\n" +
            "@target(jvm)\nextern \"java:java.lang.Math\" fun max(a: Int, b: Int): Int\n" +
            "print(abs(-3) + max(1, 2))\n", "<memory>").Compile(host);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        byte[] bytes = FletBytecodeFile.Write(result.Module!, host, new FletBytecodeWriteOptions());
        string text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("java/lang/Math", text);
        Assert.Contains("(I)I", text);
        Assert.Contains("(JJ)J", text);
    }

    [Fact]
    public void Stubs_keep_static_methods_and_rename_numeric_only_overloads()
    {
        const string listing = """
            public final class java.lang.Math {
              public static int abs(int);
                descriptor: (I)I
              public static long abs(long);
                descriptor: (J)J
              public static double abs(double);
                descriptor: (D)D
              public static float abs(float);
                descriptor: (F)F
              public static int max(int, int);
                descriptor: (II)I
              public static long max(long, long);
                descriptor: (JJ)J
              public static double max(double, double);
                descriptor: (DD)D
              public double instanceOnly();
                descriptor: ()D
              public static int[] arrays(int[]);
                descriptor: ([I)[I
            }
            """;
        string members = FletJavaStubs.FromJavap(listing);
        Assert.Contains("fun abs(a: Int): Int as \"abs(J)J\"", members);
        Assert.Contains("fun absFloat(a: Float): Float as \"abs(D)D\"", members);
        Assert.Contains("fun max(a: Int, b: Int): Int as \"max(JJ)J\"", members);
        Assert.Contains("fun maxFloat(a: Float, b: Float): Float as \"max(DD)D\"", members);
        Assert.DoesNotContain("instanceOnly", members);
        Assert.DoesNotContain("arrays", members);
        Assert.DoesNotContain("(I)I", members);

        FletCompilationResult result = CompileJvm(FletJavaStubs.ModuleSource("java.lang.Math", members) +
                                                  "\nprint(abs(-3))\nprint(absFloat(-1.5))\n");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
    }

    [Fact]
    public void Import_java_needs_the_target_jvm_header()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-java-import").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName),
                "include std\ntargets vm jvm\ninterop java\n");
            Directory.CreateDirectory(Path.Combine(directory, "java"));
            File.WriteAllText(Path.Combine(directory, FletJavaLanguage.InterfacePath("java.lang.Math")),
                "fun max(a: Int, b: Int): Int as \"max(JJ)J\"\n");
            string source = "interop java\nimport java \"java.lang.Math\" as math\nprint(math.max(1, 2))\n";
            string path = Path.Combine(directory, "main.flet");
            File.WriteAllText(path, source);
            FletCompilationResult result = FletCompilation.Create(source, path).Compile(JvmHost());
            Assert.Contains("FLET4130", Codes(result));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
