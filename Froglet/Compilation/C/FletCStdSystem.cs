using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// <c>std.cli</c>, <c>std.env</c> and <c>std.fs</c> natively: backed by the runtime functions in <c>froglet-rt.c</c>,
/// enforcing the same <c>FrogletRuntimeGrants</c> capability boundaries (FLET3006) and failure codes (FLET3002,
/// FLET3005, FLET3007) as the virtual machine.
/// </summary>
internal static class FletCStdSystem
{
    private static readonly IlValueType StringList =
        IlValueType.FromDynamic(FletTypeFacts.MakeListType(FletTypeFacts.String));

    private static readonly IlValueType NullableString =
        IlValueType.FromDynamic(FletTypeFacts.String + "?");

    private static readonly IlValueType ByteList = FletCUtf8.Bytes;

    internal static void Register()
    {
        // std.cli
        CNativeFunctions.Register("std.cli.args", 0, new CNativeFunctions.Native(
            [], StringList, "flet_std_cli_args_wrap", TakesStatus: true,
            Definition: "static FrogletValue flet_std_cli_args_wrap(FrogletStatus *status) {\n" +
                        "    return froglet_std_cli_args(&flet_list_value_String_6, status);\n}\n"));
        CNativeFunctions.Register("std.cli.eprint", 1, new CNativeFunctions.Native(
            [IlValueType.Dynamic], IlValueType.Null, "froglet_std_cli_eprint", TakesStatus: true));
        CNativeFunctions.Register("std.cli.readLine", 0, new CNativeFunctions.Native(
            [], NullableString, "froglet_std_cli_read_line", TakesStatus: true));
        CNativeFunctions.Register("std.cli.readAll", 0, new CNativeFunctions.Native(
            [], IlValueType.String, "froglet_std_cli_read_all", TakesStatus: true));
        CNativeFunctions.Register("std.cli.isTerminal", 0, new CNativeFunctions.Native(
            [], IlValueType.Boolean, "froglet_std_cli_is_terminal", TakesStatus: false));
        CNativeFunctions.Register("std.cli.frogPath", 0, new CNativeFunctions.Native(
            [], NullableString, "froglet_std_cli_frog_path", TakesStatus: true));

        // std.env
        CNativeFunctions.Register("std.env.get", 1, new CNativeFunctions.Native(
            [IlValueType.String], NullableString, "froglet_std_env_get", TakesStatus: true));

        // std.fs
        CNativeFunctions.Register("std.fs.readText", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.String, "froglet_std_fs_read_text", TakesStatus: true));
        CNativeFunctions.Register("std.fs.writeText", 2, new CNativeFunctions.Native(
            [IlValueType.String, IlValueType.String], IlValueType.Void, "froglet_std_fs_write_text", TakesStatus: true));
        CNativeFunctions.Register("std.fs.exists", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.Boolean, "froglet_std_fs_exists", TakesStatus: true));
        CNativeFunctions.Register("std.fs.list", 1, new CNativeFunctions.Native(
            [IlValueType.String], StringList, "flet_std_fs_list_wrap", TakesStatus: true,
            Definition: "static FrogletValue flet_std_fs_list_wrap(FrogletValue folder, FrogletStatus *status) {\n" +
                        "    return froglet_std_fs_list(folder, &flet_list_value_String_6, status);\n}\n"));
        CNativeFunctions.Register("std.fs.readBytes", 1, new CNativeFunctions.Native(
            [IlValueType.String], ByteList, "flet_std_fs_read_bytes_wrap", TakesStatus: true,
            Definition: "static FrogletValue flet_std_fs_read_bytes_wrap(FrogletValue path, FrogletStatus *status) {\n" +
                        "    return froglet_std_fs_read_bytes(path, &flet_list_uint8, status);\n}\n"));
        CNativeFunctions.Register("std.fs.writeBytes", 2, new CNativeFunctions.Native(
            [IlValueType.String, ByteList], IlValueType.Void, "froglet_std_fs_write_bytes", TakesStatus: true));
        CNativeFunctions.Register("std.fs.createFolder", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.Void, "froglet_std_fs_create_folder", TakesStatus: true));
    }
}
