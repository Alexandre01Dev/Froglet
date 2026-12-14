using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// OS and CLI standard library modules natively: <c>std.cli</c>, <c>std.env</c>, <c>std.fs</c> and <c>std.process</c>.
/// The heavy lifting lives once in <c>froglet-rt.c</c> (<c>froglet_os_*</c>); thin wrappers here pass the unit's
/// <c>List&lt;String&gt;</c> (<c>flet_list_value_String_6</c>) and <c>List&lt;UInt8&gt;</c> (<c>flet_list_uint8</c>)
/// definitions.
/// </summary>
internal static class FletCOs
{
    private static readonly IlValueType StringList =
        IlValueType.FromDynamic(FletTypeFacts.MakeListType(FletTypeFacts.String));

    private static readonly IlValueType ByteList =
        IlValueType.FromDynamic(FletTypeFacts.MakeListType(FletTypeFacts.UInt8));

    private static readonly IlValueType NullableString =
        IlValueType.FromDynamic(FletTypeFacts.String + "?");

    private static IlValueType Integer()
    {
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Int, out FletNumericType? integer);
        return IlValueType.FromNumeric(integer!);
    }

    internal static void Register()
    {
        // std.cli
        CNativeFunctions.Register("std.cli.args", 0, new CNativeFunctions.Native(
            [], StringList, "flet_os_cli_args", TakesStatus: true,
            "static FrogletValue flet_os_cli_args(FrogletStatus *status) {\n" +
            "    return froglet_os_cli_args(&flet_list_value_String_6, status);\n}\n"));
        CNativeFunctions.Register("std.cli.eprint", 1, new CNativeFunctions.Native(
            [IlValueType.Dynamic], IlValueType.Null, "froglet_os_cli_eprint", TakesStatus: true));
        CNativeFunctions.Register("std.cli.readLine", 0, new CNativeFunctions.Native(
            [], NullableString, "froglet_os_cli_read_line", TakesStatus: true));
        CNativeFunctions.Register("std.cli.readAll", 0, new CNativeFunctions.Native(
            [], IlValueType.String, "froglet_os_cli_read_all", TakesStatus: true));
        CNativeFunctions.Register("std.cli.isTerminal", 0, new CNativeFunctions.Native(
            [], IlValueType.Boolean, "froglet_os_cli_is_terminal", TakesStatus: false));
        CNativeFunctions.Register("std.cli.frogPath", 0, new CNativeFunctions.Native(
            [], NullableString, "froglet_os_cli_frog_path", TakesStatus: true));

        // std.env
        CNativeFunctions.Register("std.env.get", 1, new CNativeFunctions.Native(
            [IlValueType.String], NullableString, "froglet_os_env_get", TakesStatus: true));

        // std.fs
        CNativeFunctions.Register("std.fs.readText", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.String, "froglet_os_fs_read_text", TakesStatus: true));
        CNativeFunctions.Register("std.fs.writeText", 2, new CNativeFunctions.Native(
            [IlValueType.String, IlValueType.String], IlValueType.Void, "froglet_os_fs_write_text", TakesStatus: true));
        CNativeFunctions.Register("std.fs.exists", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.Boolean, "froglet_os_fs_exists", TakesStatus: true));
        CNativeFunctions.Register("std.fs.list", 1, new CNativeFunctions.Native(
            [IlValueType.String], StringList, "flet_os_fs_list", TakesStatus: true,
            "static FrogletValue flet_os_fs_list(FrogletValue folder, FrogletStatus *status) {\n" +
            "    return froglet_os_fs_list(folder, &flet_list_value_String_6, status);\n}\n"));
        CNativeFunctions.Register("std.fs.readBytes", 1, new CNativeFunctions.Native(
            [IlValueType.String], ByteList, "flet_os_fs_read_bytes", TakesStatus: true,
            "static FrogletValue flet_os_fs_read_bytes(FrogletValue path, FrogletStatus *status) {\n" +
            "    return froglet_os_fs_read_bytes(path, &flet_list_uint8, status);\n}\n"));
        CNativeFunctions.Register("std.fs.writeBytes", 2, new CNativeFunctions.Native(
            [IlValueType.String, ByteList], IlValueType.Void, "froglet_os_fs_write_bytes", TakesStatus: true));
        CNativeFunctions.Register("std.fs.createFolder", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.Void, "froglet_os_fs_create_folder", TakesStatus: true));

        // std.process
        CNativeFunctions.Register("std.process.run", 1, new CNativeFunctions.Native(
            [IlValueType.String], Integer(), "flet_os_process_run_1", TakesStatus: true,
            "static int64_t flet_os_process_run_1(FrogletValue program, FrogletStatus *status) {\n" +
            "    return froglet_os_process_run(program, froglet_null(), false, status);\n}\n"));
        CNativeFunctions.Register("std.process.run", 2, new CNativeFunctions.Native(
            [IlValueType.String, StringList], Integer(), "flet_os_process_run_2", TakesStatus: true,
            "static int64_t flet_os_process_run_2(FrogletValue program, FrogletValue args, FrogletStatus *status) {\n" +
            "    return froglet_os_process_run(program, args, true, status);\n}\n"));
        CNativeFunctions.Register("std.process.output", 1, new CNativeFunctions.Native(
            [IlValueType.String], IlValueType.String, "flet_os_process_output_1", TakesStatus: true,
            "static FrogletValue flet_os_process_output_1(FrogletValue program, FrogletStatus *status) {\n" +
            "    return froglet_os_process_output(program, froglet_null(), false, status);\n}\n"));
        CNativeFunctions.Register("std.process.output", 2, new CNativeFunctions.Native(
            [IlValueType.String, StringList], IlValueType.String, "flet_os_process_output_2", TakesStatus: true,
            "static FrogletValue flet_os_process_output_2(FrogletValue program, FrogletValue args, FrogletStatus *status) {\n" +
            "    return froglet_os_process_output(program, args, true, status);\n}\n"));
    }
}
