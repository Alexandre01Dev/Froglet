using System.Globalization;
using System.Text;
using Froglet.Compilation.Il;
using Froglet.StandardLibrary.Dom;
using Froglet.StandardLibrary.Platform;
using Froglet.StandardLibrary.Trace;

namespace Froglet.Compilation.C;

/// <summary>
/// std.dom and std.json natively (frog build --lib): each member of <see cref="DomApi"/> is a C function that asks the
/// page's host through the table it attached (<c>&lt;lib&gt;_dom_attach</c>, Docs/froglet/c-abi.md), and std.json is a
/// reader of its own whose values live until the exported call that parsed them returns.
/// </summary>
/// <remarks>
/// <para>
/// A page value (an element, the document, an event…) is a <c>FROGLET_HANDLE</c>: the host's 64-bit id in the
/// payload and the type's tag (<see cref="DomApi.Types"/>, 8 for Json) in the auxiliary byte. It is not counted: the
/// host owns the node, and a handle to a node the host no longer has fails there, as a missing element does.
/// </para>
/// <para>
/// A function given to addEventListener, setTimeout or onMessage is kept in the library's table of listeners and the
/// host is handed its index; the host calls <c>&lt;lib&gt;_dom_dispatch</c> or <c>&lt;lib&gt;_dom_message</c> with it.
/// The same function value has the same index, so removeEventListener names what addEventListener added. The host
/// lets an index go (<c>&lt;lib&gt;_dom_forget</c>) once nothing it keeps names it (a timer that ran or was cleared, a
/// listener removed): the function is released and its slot taken by the next one, so a script that sets a timer at
/// every gesture holds as many functions as it has live timers and listeners, not one for each it ever set.
/// </para>
/// </remarks>
internal static class FletCDom
{
    /// <summary>The tag of a Json handle.</summary>
    internal const int JsonTag = 8;

    /// <summary>The marker a unit that uses std.dom or std.json carries, which makes the library export the page functions.</summary>
    internal const string Marker = "FROGLET_DOM_RT";

    private static int s_registered;

    /// <summary>Whether a written type is a page value or a Json value, nullable or not.</summary>
    internal static bool IsHandleTypeName(string typeName)
    {
        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        return DomApi.IsHandleType(name) || name == "Json";
    }

    /// <summary>Declares every std.dom and std.json member in <see cref="CNativeFunctions"/>, once.</summary>
    internal static void Register()
    {
        if (Interlocked.Exchange(ref s_registered, 1) != 0)
            return;
        int index = 0;
        foreach (DomMember member in DomApi.Members)
        {
            string name = "froglet_dom_m" + index.ToString(CultureInfo.InvariantCulture);
            index++;
            // bind and list are compiled into calls of Froglet the compiler writes (FletDomSynthesis): no C of their own.
            if (member.Kind == DomMemberKind.Function && member.Op == 0 && member.Js.Length == 0)
                continue;
            int optional = member.Parameters.Length - member.RequiredParameters;
            for (int left = 0; left <= optional; left++)
            {
                int given = member.Parameters.Length - left;
                string function = left == 0 ? name : name + "_" + given.ToString(CultureInfo.InvariantCulture);
                IlValueType[] parameters = Flat(member).Take(given + (member.Kind is DomMemberKind.Global or DomMemberKind.Function ? 0 : 1))
                    .Select(Il).ToArray();
                string returns = member.Kind == DomMemberKind.Set ? member.Parameters[0].Type : member.Return;
                CNativeFunctions.Register(DomApi.ModuleName + "." + member.FlatName, parameters.Length,
                    new CNativeFunctions.Native(parameters, Il(returns), function, TakesStatus: true,
                        Definition: Runtime + RenderMember(member, function, given)));
            }
        }
        foreach (JsonMember member in StandardJsonModule.Members)
        {
            bool receiver = member.Kind != DomMemberKind.Function;
            IlValueType[] parameters = (receiver ? [Il("Json")] : Array.Empty<IlValueType>())
                .Concat(member.Parameters.Select(parameter => Il(parameter.Type))).ToArray();
            CNativeFunctions.Register(StandardJsonModule.ModuleName + "." + member.FlatName, parameters.Length,
                new CNativeFunctions.Native(parameters, Il(member.Return), member.CFunction, TakesStatus: true,
                    Definition: Runtime + JsonRuntime));
        }
        // std.trace's natives (StandardTraceModule.cs): operations 180 to 183 of the attached page host. measure itself
        // is a function the compiler writes (FletTraceSynthesis), whose defer reaches the end on every way out.
        IlValueType text = Il("String");
        (string Name, IlValueType[] Parameters, IlValueType Result, string Function)[] trace =
        [
            ("mark", [text], Il("Void"), "froglet_trace_mark_1"),
            ("mark", [text, text], Il("Void"), "froglet_trace_mark"),
            ("report", [text], Il("Bool"), "froglet_trace_report"),
            (TraceApi.BeginName, [text], Il("Void"), "froglet_trace_begin"),
            (TraceApi.EndName, [], Il("Void"), "froglet_trace_end"),
            ("plot", [text, IlValueType.FromDynamic("Float")], Il("Void"), "froglet_trace_plot"),
            ("frame", [], Il("Void"), "froglet_trace_frame"),
            ("frame", [text], Il("Void"), "froglet_trace_frame_1")
        ];
        // A program on its own (frog run --native builds it with FROGLET_STANDALONE) has no page host, and none of
        // the page runtime: its std.trace goes to Tracy when the build is instrumented, and nowhere otherwise.
        foreach ((string name, IlValueType[] parameters, IlValueType result, string function) in trace)
            CNativeFunctions.Register(TraceApi.ModuleName + "." + name, parameters.Length,
                new CNativeFunctions.Native(parameters, result, function, TakesStatus: false,
                    Definition: "#ifndef FROGLET_STANDALONE\n" + Runtime + "#endif\n" + TraceRuntime));
        // std.memory's natives (StandardMemoryModule.cs): the runtime's world and collector (froglet-rt-mem.h).
        foreach ((string function, IlValueType[] parameters, IlValueType result, string cFunction) in
            ((string, IlValueType[], IlValueType, string)[])[
                ("collect", [], Il("Int"), "froglet_memory_collect"),
                ("collectFor", [Il("Int")], Il("Int"), "froglet_memory_collect_for"),
                ("bytes", [], Il("Int"), "froglet_memory_bytes"),
                ("underPressure", [], IlValueType.Boolean, "froglet_memory_under_pressure")])
            CNativeFunctions.Register(StandardLibrary.Memory.StandardMemoryModule.NativeHostModule + "." + function,
                parameters.Length, new CNativeFunctions.Native(parameters, result, cFunction, TakesStatus: false));
        // std.system's natives (StandardSystemModule.cs): operation 190 of the attached page host, which answers only a
        // page granted `system`.
        CNativeFunctions.Register(StandardLibrary.SystemInfo.SystemApi.NativeHostModule + ".ask", 2,
            new CNativeFunctions.Native([text, text], IlValueType.String, "froglet_system_ask", TakesStatus: true,
                Definition: Runtime + SystemRuntime));
        CNativeFunctions.Register(StandardLibrary.SystemInfo.SystemApi.NativeHostModule + ".available", 0,
            new CNativeFunctions.Native([], IlValueType.Boolean, "froglet_system_available", TakesStatus: false,
                Definition: Runtime + SystemRuntime));
        // std.project's natives (StandardProjectModule.cs): operation 191 of the attached page host, which answers only
        // an app granted `project`.
        CNativeFunctions.Register(StandardLibrary.Projects.ProjectApi.NativeHostModule + ".ask", 2,
            new CNativeFunctions.Native([text, text], IlValueType.String, "froglet_project_ask", TakesStatus: true,
                Definition: Runtime + ProjectRuntime));
        CNativeFunctions.Register(StandardLibrary.Projects.ProjectApi.NativeHostModule + ".available", 0,
            new CNativeFunctions.Native([], IlValueType.Boolean, "froglet_project_available", TakesStatus: false,
                Definition: Runtime + ProjectRuntime));
        // std.unbound's natives (StandardUnboundModule.cs): operation 192 of the attached page host, which answers only
        // an app granted `unbound`.
        CNativeFunctions.Register(StandardLibrary.Unbound.UnboundApi.NativeHostModule + ".ask", 2,
            new CNativeFunctions.Native([text, text], IlValueType.String, "froglet_unbound_ask", TakesStatus: true,
                Definition: Runtime + UnboundRuntime));
        CNativeFunctions.Register(StandardLibrary.Unbound.UnboundApi.NativeHostModule + ".available", 0,
            new CNativeFunctions.Native([], IlValueType.Boolean, "froglet_unbound_available", TakesStatus: false,
                Definition: Runtime + UnboundRuntime));
        // std.platform's natives (StandardPlatformModule.cs): what the attached page's root says, else the build's.
        foreach (string function in (string[])["name", "form"])
            CNativeFunctions.Register(StandardPlatformModule.NativeHostModule + "." + function, 0,
                new CNativeFunctions.Native([], IlValueType.String, "froglet_platform_" + function, TakesStatus: true,
                    Definition: Runtime + PlatformRuntime));
    }

    private static IEnumerable<string> Flat(DomMember member) =>
        member.Kind is DomMemberKind.Global or DomMemberKind.Function
            ? member.Parameters.Select(parameter => parameter.Type)
            : [member.Type, .. member.Parameters.Select(parameter => parameter.Type)];

    /// <summary>How a Froglet type crosses a page call natively: Int, Bool and String as themselves, anything else dynamic.</summary>
    private static IlValueType Il(string type) => type switch
    {
        "Int" => IlValueType.FromDynamic("Int"),
        "Bool" => IlValueType.Boolean,
        "String" => IlValueType.String,
        "Void" => IlValueType.Null,
        _ => IlValueType.Dynamic
    };

    private static string CType(string type) => type switch
    {
        "Int" => "int64_t",
        "Bool" => "bool",
        "Void" => "void",
        _ => "FrogletValue"
    };

    private static string Zero(string type) => type switch
    {
        "Int" => "0",
        "Bool" => "false",
        "Void" => "",
        _ => "froglet_null()"
    };

    private static int Tag(string type) =>
        DomApi.Types.TryGetValue(type.TrimEnd('?'), out int tag) ? tag : type.TrimEnd('?') == "Json" ? JsonTag : 0;

    /// <summary>One member as C: its arguments put in a FrogletDomCall, the host asked, its answer converted.</summary>
    private static string RenderMember(DomMember member, string function, int given)
    {
        string returns = member.Kind == DomMemberKind.Set ? member.Parameters[0].Type : member.Return;
        bool hasReceiver = member.Kind is not (DomMemberKind.Global or DomMemberKind.Function);
        List<(string Name, string Type)> parameters = [];
        if (hasReceiver)
            parameters.Add(("receiver", member.Type));
        for (int index = 0; index < given; index++)
            parameters.Add(("a" + index.ToString(CultureInfo.InvariantCulture), member.Parameters[index].Type));

        StringBuilder c = new();
        c.Append("static FROGLET_MAYBE_UNUSED ").Append(CType(returns)).Append(' ').Append(function).Append('(');
        foreach ((string name, string type) in parameters)
            c.Append(CType(type)).Append(' ').Append(name).Append(", ");
        c.AppendLine("FrogletStatus *status) {");
        string fail = "        return" + (returns == "Void" ? "" : " " + Zero(returns)) + ";";

        // A node's key (dom.list's state): its handle's number as text, without a host call.
        if (member.Name == DomApi.NodeKeyName)
        {
            c.AppendLine("    int64_t node = 0;");
            c.AppendLine("    if (!froglet_dom_node(a0, 2, &node, status))\n        return froglet_null();");
            c.AppendLine("    char digits[24];\n    size_t at = sizeof digits;\n    uint64_t rest = (uint64_t)node;");
            c.AppendLine("    do {\n        digits[--at] = (char)('0' + rest % 10u);\n        rest /= 10u;\n    } while (rest != 0u && at > 0);");
            c.AppendLine("    FrogletValue out = froglet_null();");
            c.AppendLine("    if (froglet_lib_text_from_utf8(digits + at, sizeof digits - at, &out, status) != 0)\n        return froglet_null();");
            c.AppendLine("    return out;\n}");
            return c.ToString();
        }

        // Members that need no host: a handle on the same node with another tag, the console.
        if (member.Op == 0)
        {
            if (member.Kind == DomMemberKind.Global)
            {
                c.Append("    (void)status;\n    return froglet_dom_handle(0, ").Append(Tag(returns)).AppendLine(");\n}");
                return c.ToString();
            }
            c.Append("    int64_t node = 0;\n    if (!froglet_dom_node(receiver, ").Append(Tag(member.Type)).AppendLine(", &node, status))");
            c.AppendLine(fail);
            c.Append("    return froglet_dom_handle(node, ").Append(Tag(returns)).AppendLine(");\n}");
            return c.ToString();
        }

        // A document belongs to the current page invocation. Mutable properties
        // and all other members still go through the host on every access.
        bool document = member.Kind == DomMemberKind.Global && member.Name == "document";
        if (document)
        {
            c.AppendLine("    if (froglet_dom_document_id > 0)");
            c.Append("        return froglet_dom_handle(froglet_dom_document_id, ").Append(Tag(returns)).AppendLine(");");
        }
        c.AppendLine("    FrogletDomCall call;\n    memset(&call, 0, sizeof call);");
        c.Append("    call.op = ").Append(member.Op.ToString(CultureInfo.InvariantCulture)).AppendLine("u;");
        c.AppendLine("    call.number = -1;");
        c.AppendLine("    char *owned[2] = { NULL, NULL };\n    int texts = 0, numbers = 0;\n    (void)texts;\n    (void)numbers;");
        c.AppendLine("    bool ok = true;");
        List<string> fresh = [];
        foreach ((string name, string type) in parameters)
        {
            if (name == "receiver")
            {
                c.Append("    ok = ok && froglet_dom_node(receiver, ").Append(Tag(type)).AppendLine(", &call.node, status);");
                continue;
            }
            switch (type)
            {
                case "String":
                    c.Append("    ok = ok && froglet_dom_text_argument(&call, ").Append(name).AppendLine(", owned, &texts, status);");
                    break;
                case "Int":
                    c.Append("    froglet_dom_number_argument(&call, ").Append(name).AppendLine(", &numbers);");
                    break;
                case "Bool":
                    // (Always in number, so that a Bool left out, -1, differs from false.)
                    c.Append("    call.number = ").Append(name).AppendLine(" ? 1 : 0;");
                    break;
                case "Any" when member.Name is "append" or "prepend":
                    // A String's text (one host call makes the text node and puts it), else a node: an Element, a
                    // Text, a DocumentFragment.
                    c.Append("    if (ok) {\n        if (").Append(name).AppendLine(".kind == FROGLET_STRING) {");
                    c.Append("            call.op = ").Append((DomApi.OpAppendText + (member.Name == "prepend" ? 1 : 0))
                        .ToString(CultureInfo.InvariantCulture)).AppendLine("u;");
                    c.Append("            ok = froglet_dom_text_argument(&call, ").Append(name).AppendLine(", owned, &texts, status);");
                    c.AppendLine("        } else {\n            int64_t node = 0;");
                    c.Append("            ok = froglet_dom_node(").Append(name).Append(", ")
                        .Append(Tag("Node").ToString(CultureInfo.InvariantCulture)).AppendLine(", &node, status);");
                    c.AppendLine("            froglet_dom_number_argument(&call, node, &numbers);\n        }\n    }");
                    break;
                case "Any" when member.Type == "Console":
                    // console.log(value): the value as str() shows it, a String as it is.
                    c.Append("    if (ok) {\n        FrogletValue shown = ").Append(name).Append(".kind == FROGLET_STRING ? froglet_retain(")
                        .Append(name).Append(") : froglet_text_display_value(").Append(name).AppendLine(", status);");
                    c.AppendLine("        ok = status->code == NULL && froglet_dom_text_argument(&call, shown, owned, &texts, status);");
                    c.AppendLine("        froglet_release(&shown);\n    }");
                    break;
                case "Any":
                    // A listener or a callback: its index in the library's table (0 for one never added, on removal).
                    // One this call added and the host then refused is let go again: the host never holds it, so no
                    // _dom_forget would ever free its slot.
                    bool add = member.Name != "removeEventListener";
                    if (add)
                    {
                        fresh.Add("fresh_" + name);
                        c.Append("    int64_t fresh_").Append(name).AppendLine(" = 0;");
                    }
                    c.Append("    if (ok) {\n        int64_t listener = froglet_dom_listener(").Append(name).Append(", ")
                        .Append(add ? "true, &fresh_" + name : "false, NULL").AppendLine(", status);");
                    c.AppendLine("        ok = listener >= 0;\n        froglet_dom_number_argument(&call, listener, &numbers);\n    }");
                    if (!add)
                        c.AppendLine("    if (ok && call.other == 0) {\n        froglet_dom_free(owned);\n        return;\n    }");
                    break;
                default:
                {
                    // A page value: an element (or a fragment), or null where the parameter is nullable.
                    bool nullable = type.EndsWith('?');
                    c.Append("    if (ok) {\n        int64_t node = 0;\n");
                    if (nullable)
                        c.Append("        if (").Append(name).AppendLine(".kind != FROGLET_NULL)");
                    c.Append("        ok = froglet_dom_node(").Append(name).Append(", ").Append(Tag(type))
                        .AppendLine(", &node, status);");
                    c.AppendLine("        froglet_dom_number_argument(&call, node, &numbers);\n    }");
                    break;
                }
            }
        }
        c.AppendLine("    FrogletDomResult result;");
        c.AppendLine("    ok = ok && froglet_dom_invoke(&call, &result, status);");
        c.AppendLine("    froglet_dom_free(owned);");
        foreach (string added in fresh)
            c.Append("    if (!ok && ").Append(added).Append(" > 0)\n        froglet_dom_forget_listener(").Append(added).AppendLine(");");
        c.AppendLine("    if (!ok)").AppendLine(fail);
        switch (returns)
        {
            case "Void":
                c.AppendLine("    return;");
                break;
            case "Int":
                c.AppendLine("    return result.value;");
                break;
            case "Bool":
                c.AppendLine("    return result.value != 0;");
                break;
            case "String" when member.Kind == DomMemberKind.Set:
                // An assignment's value is what was assigned.
                c.Append("    return froglet_retain(").Append(parameters[^1].Name).AppendLine(");");
                break;
            case "String":
                c.AppendLine("    return froglet_dom_result_text(&result, false, status);");
                break;
            case "String?":
                c.AppendLine("    return froglet_dom_result_text(&result, true, status);");
                break;
            case "List<Element>":
                c.AppendLine("    return froglet_dom_result_nodes(&result, status);");
                break;
            case "Node":
                // appendChild and insertBefore answer the node they were given, with its own type.
                c.AppendLine("    return froglet_retain(a0);");
                break;
            default:
            {
                int tag = Tag(returns);
                if (returns.EndsWith('?'))
                    c.AppendLine("    if (result.value <= 0)\n        return froglet_null();");
                else
                    c.AppendLine("    if (result.value <= 0) {\n        froglet_fail(status, \"" + DomApi.NullReceiverCode +
                        "\", \"The page has no such node.\");\n        return froglet_null();\n    }");
                if (document)
                    c.AppendLine("    froglet_dom_document_id = result.value;");
                c.Append("    return froglet_dom_handle(result.value, ").Append(tag.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
                break;
            }
        }
        c.AppendLine("}");
        return c.ToString();
    }

    /// <summary>The C the page members share, emitted once per unit (guarded), before the first member that needs it.</summary>
    internal static readonly string Runtime = """
        #ifndef FROGLET_DOM_RT
        #define FROGLET_DOM_RT 1
        #ifndef FROGLET_DOM_TYPES
        #define FROGLET_DOM_TYPES 1
        typedef struct FrogletDomCall {
            uint32_t op;
            uint32_t reserved;
            int64_t node;
            int64_t other;
            int64_t number;
            const char *text;
            size_t text_length;
            const char *text2;
            size_t text2_length;
        } FrogletDomCall;
        typedef struct FrogletDomResult {
            int32_t status;
            int32_t has_text;
            int64_t value;
            const char *text;
            size_t text_length;
            const int64_t *nodes;
            size_t node_count;
        } FrogletDomResult;
        typedef void (*FrogletDomHostFn)(void *context, const FrogletDomCall *call, FrogletDomResult *result);
        #endif
        FROGLET_MAYBE_UNUSED static FrogletDomHostFn froglet_dom_host;
        FROGLET_MAYBE_UNUSED static void *froglet_dom_context;
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_document_id;
        FROGLET_MAYBE_UNUSED static FrogletValue *froglet_dom_listeners;
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_count;
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_capacity;
        /* The slots holding a function: the others were let go by the host (dom_forget) and are taken again. */
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_live;
        /* No slot below it was let go: where the next function looks for a free one. */
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_free_from;
        /* The table's slots by function (its reference), so that a function is found without walking the table:
         * open addressing in a power of two of entries, each a slot (from 1), 0 for none, -1 for one let go since. A
         * page that builds 6,000 rows with a listener each walked the table twice for each: 90 million steps a render. */
        FROGLET_MAYBE_UNUSED static int64_t *froglet_dom_listener_index;
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_index_capacity;
        /* The entries not 0: the slots held, and those let go since the index was last built. */
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_index_used;
        FROGLET_MAYBE_UNUSED static char froglet_dom_message[256];
        /* std.trace: how many measures are open, and which of the 64 innermost reached the host (bit d: depth d). */
        FROGLET_MAYBE_UNUSED static int64_t froglet_trace_depth;
        FROGLET_MAYBE_UNUSED static uint64_t froglet_trace_sent;
        #define FROGLET_DOM_MAX_LISTENERS 65536
        FROGLET_MAYBE_UNUSED static const FrogletListDef froglet_dom_value_list =
            { "List<Element>", FROGLET_NULL, (uint16_t)sizeof(FrogletValue), NULL, true, false };

        static inline FrogletValue froglet_dom_handle(int64_t id, int tag) {
            FrogletValue value = froglet_null();
            value.payload.bits = (uint64_t)id;
            value.kind = FROGLET_HANDLE;
            value.auxiliary = (uint8_t)tag;
            return value;
        }

        /* A page value of the expected tag (0: any), or null: FLET3304 as a missing element in a browser. */
        FROGLET_MAYBE_UNUSED static bool froglet_dom_node(FrogletValue value, int tag, int64_t *out, FrogletStatus *status) {
            if (value.kind == FROGLET_NULL) {
                froglet_fail(status, "FLET3304", "The receiver of a page call is null (an element that was not found?).");
                return false;
            }
            /* (11, a Node parameter, takes an Element, a Text or a DocumentFragment: 2, 9, 10.) */
            bool fits = tag == 0 || value.auxiliary == tag ||
                (tag == 11 && (value.auxiliary == 2 || value.auxiliary == 9 || value.auxiliary == 10));
            if (value.kind != FROGLET_HANDLE || !fits || value.auxiliary == 8) {
                froglet_fail(status, "FLET2005", "A page call was given a value of another type.");
                return false;
            }
            *out = (int64_t)value.payload.bits;
            return true;
        }

        FROGLET_MAYBE_UNUSED static void froglet_dom_free(char **owned) {
            free(owned[0]);
            free(owned[1]);
            owned[0] = owned[1] = NULL;
        }

        /* A String argument: text, then text2, as UTF-8 the call owns until the host answers. */
        FROGLET_MAYBE_UNUSED static bool froglet_dom_text_argument(FrogletDomCall *call, FrogletValue value, char **owned,
                int *texts, FrogletStatus *status) {
            if (value.kind != FROGLET_STRING) {
                froglet_fail(status, "FLET2005", "A page call expects a String.");
                return false;
            }
            size_t length = 0;
            char *utf8 = froglet_lib_text_to_utf8(value, &length);
            if (utf8 == NULL) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A page call's text could not be allocated.");
                return false;
            }
            owned[*texts] = utf8;
            if (*texts == 0) {
                call->text = utf8;
                call->text_length = length;
            } else {
                call->text2 = utf8;
                call->text2_length = length;
            }
            (*texts)++;
            return true;
        }

        /* A handle, a listener or an Int: other, then number (a Bool is always number). */
        FROGLET_MAYBE_UNUSED static void froglet_dom_number_argument(FrogletDomCall *call, int64_t value, int *numbers) {
            if (*numbers == 0)
                call->other = value;
            else
                call->number = value;
            (*numbers)++;
        }

        /* Whether a listener index names a function the table holds (not one the host let go). */
        static inline bool froglet_dom_listener_held(int64_t listener) {
            return listener >= 1 && listener <= froglet_dom_listener_count
                && froglet_dom_listeners[listener - 1].kind != FROGLET_NULL;
        }

        /* Where a function's entry starts looking in the index (`froglet_dom_listener_index`). */
        static inline uint64_t froglet_dom_listener_hash(const void *reference) {
            uint64_t h = (uint64_t)(uintptr_t)reference * UINT64_C(0x9E3779B97F4A7C15);
            return h ^ (h >> 29);
        }

        /* The slot (from 1) that holds the function of this reference, or 0. */
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener_find(const void *reference) {
            if (froglet_dom_listener_index_capacity == 0)
                return 0;
            uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
            for (uint64_t at = froglet_dom_listener_hash(reference) & mask;; at = (at + 1) & mask) {
                int64_t slot = froglet_dom_listener_index[at];
                if (slot == 0)
                    return 0;
                if (slot > 0 && froglet_dom_listeners[slot - 1].kind != FROGLET_NULL
                        && froglet_dom_listeners[slot - 1].payload.reference == reference)
                    return slot;
            }
        }

        /* The slot (from 1) put in the index under the function it holds: room made first (`_reserve`). */
        FROGLET_MAYBE_UNUSED static void froglet_dom_listener_index_put(int64_t slot) {
            uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
            uint64_t at = froglet_dom_listener_hash(froglet_dom_listeners[slot - 1].payload.reference) & mask;
            while (froglet_dom_listener_index[at] > 0)
                at = (at + 1) & mask;
            if (froglet_dom_listener_index[at] == 0)
                froglet_dom_listener_index_used++;
            froglet_dom_listener_index[at] = slot;
        }

        /* Room in the index for one more function, at most half of its entries taken: built again from the table,
         * without the slots let go, four times as large as the functions held when it must grow. False when it cannot
         * be allocated. */
        FROGLET_MAYBE_UNUSED static bool froglet_dom_listener_index_reserve(void) {
            if ((froglet_dom_listener_index_used + 1) * 2 <= froglet_dom_listener_index_capacity)
                return true;
            int64_t capacity = 16;
            while (capacity < (froglet_dom_listener_live + 1) * 4)
                capacity *= 2;
            int64_t *index = (int64_t *)froglet_mem_alloc((size_t)capacity * sizeof(int64_t));
            if (index == NULL)
                return false;
            memset(index, 0, (size_t)capacity * sizeof(int64_t));
            froglet_mem_free(froglet_dom_listener_index);
            froglet_dom_listener_index = index;
            froglet_dom_listener_index_capacity = capacity;
            froglet_dom_listener_index_used = 0;
            for (int64_t slot = 1; slot <= froglet_dom_listener_count; slot++)
                if (froglet_dom_listeners[slot - 1].kind != FROGLET_NULL)
                    froglet_dom_listener_index_put(slot);
            return true;
        }

        /* The index of a function in the table of listeners, added when asked (in the first slot let go, else at the
         * end); 0 for one never added. *fresh gets the index when this call added it (the caller lets it go if the
         * host refuses it). */
        FROGLET_MAYBE_UNUSED static int64_t froglet_dom_listener(FrogletValue function, bool add, int64_t *fresh,
                FrogletStatus *status) {
            if (function.kind != FROGLET_FUNCTION || (function.auxiliary & FROGLET_AUX_FRAME)) {
                froglet_fail(status, "FLET2028", "A listener must be a function.");
                return -1;
            }
            int64_t held = froglet_dom_listener_find(function.payload.reference);
            if (held > 0)
                return held;
            if (!add)
                return 0;
            if (froglet_dom_listener_live >= FROGLET_DOM_MAX_LISTENERS) {
                froglet_fail(status, "FLET3306", "A page script may hold 65536 listeners at most.");
                return -1;
            }
            if (!froglet_dom_listener_index_reserve()) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The index of listeners could not grow.");
                return -1;
            }
            if (froglet_dom_listener_live < froglet_dom_listener_count) {
                for (int64_t index = froglet_dom_listener_free_from; index < froglet_dom_listener_count; index++)
                    if (froglet_dom_listeners[index].kind == FROGLET_NULL) {
                        froglet_dom_listeners[index] = froglet_retain(function);
                        froglet_dom_listener_live++;
                        froglet_dom_listener_free_from = index + 1;
                        froglet_dom_listener_index_put(index + 1);
                        if (fresh != NULL)
                            *fresh = index + 1;
                        return index + 1;
                    }
            }
            if (froglet_dom_listener_count == froglet_dom_listener_capacity) {
                int64_t grown = froglet_dom_listener_capacity < 16 ? 16 : froglet_dom_listener_capacity * 2;
                FrogletValue *table = (FrogletValue *)froglet_mem_realloc(froglet_dom_listeners, (size_t)grown * sizeof(FrogletValue));
                if (table == NULL) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The table of listeners could not grow.");
                    return -1;
                }
                froglet_dom_listeners = table;
                froglet_dom_listener_capacity = grown;
            }
            froglet_dom_listeners[froglet_dom_listener_count++] = froglet_retain(function);
            froglet_dom_listener_live++;
            froglet_dom_listener_index_put(froglet_dom_listener_count);
            if (fresh != NULL)
                *fresh = froglet_dom_listener_count;
            return froglet_dom_listener_count;
        }

        /* A listener the host keeps no more (dom_forget): its function released, its slot free for the next one. */
        FROGLET_MAYBE_UNUSED static bool froglet_dom_forget_listener(int64_t listener) {
            if (!froglet_dom_listener_held(listener))
                return false;
            uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
            uint64_t at = froglet_dom_listener_hash(froglet_dom_listeners[listener - 1].payload.reference) & mask;
            while (froglet_dom_listener_index[at] != listener)
                at = (at + 1) & mask;
            froglet_dom_listener_index[at] = -1;
            froglet_release(&froglet_dom_listeners[listener - 1]);
            froglet_dom_listener_live--;
            if (listener - 1 < froglet_dom_listener_free_from)
                froglet_dom_listener_free_from = listener - 1;
            return true;
        }

        /* The host asked: its refusal is FLET3305, a node it does not have FLET3304, a bound FLET3306. */
        FROGLET_MAYBE_UNUSED static bool froglet_dom_invoke(FrogletDomCall *call, FrogletDomResult *result,
                FrogletStatus *status) {
            memset(result, 0, sizeof *result);
            if (froglet_dom_host == NULL) {
                froglet_fail(status, "FLET3301", "std.dom needs a page: the host attaches one with <lib>_dom_attach.");
                return false;
            }
            froglet_dom_host(froglet_dom_context, call, result);
            if (result->status == 0)
                return true;
            size_t length = result->text != NULL ? result->text_length : 0;
            if (length >= sizeof froglet_dom_message)
                length = sizeof froglet_dom_message - 1;
            if (length > 0)
                memcpy(froglet_dom_message, result->text, length);
            froglet_dom_message[length] = '\0';
            const char *code = result->status == 2 ? "FLET3304" : result->status == 3 ? "FLET3306" : "FLET3305";
            froglet_fail(status, code, length > 0 ? froglet_dom_message : "The page refused the call.");
            return false;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_dom_result_text(const FrogletDomResult *result, bool nullable,
                FrogletStatus *status) {
            if (nullable && !result->has_text)
                return froglet_null();
            FrogletValue out = froglet_null();
            size_t length = result->text != NULL ? result->text_length : 0;
            if (froglet_lib_text_from_utf8(length > 0 ? result->text : "", length, &out, status) == 0)
                return out;
            if (status->code == NULL)
                froglet_fail(status, "FLET3305", "The page answered text that is not UTF-8.");
            return froglet_null();
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_dom_result_nodes(const FrogletDomResult *result,
                FrogletStatus *status) {
            int64_t count = result->nodes != NULL ? (int64_t)result->node_count : 0;
            FrogletValue list = froglet_list_new(&froglet_dom_value_list, count, status);
            if (status->code != NULL)
                return froglet_null();
            FrogletValue *items = (FrogletValue *)froglet_as_list(list)->items;
            for (int64_t index = 0; index < count; index++)
                items[index] = froglet_dom_handle(result->nodes[index], 2);
            froglet_as_list(list)->count = count;
            return list;
        }

        /* Calls a listener with its arguments (as many as it takes, up to what is given): a page's own call. */
        FROGLET_MAYBE_UNUSED static void froglet_dom_call_listener(int64_t listener, const FrogletValue *arguments,
                int32_t given, FrogletStatus *status) {
            if (!froglet_dom_listener_held(listener)) {
                froglet_fail(status, "FLET2028", "The host named no listener of this library.");
                return;
            }
            FrogletClosure *closure = froglet_as_closure(froglet_dom_listeners[listener - 1]);
            int32_t count = closure->definition->parameter_count;
            if (count > given) {
                froglet_fail(status, "FLET2029", "The listener takes more arguments than the page gives.");
                return;
            }
            FrogletValue returned = closure->definition->invoke(closure, count > 0 ? arguments : NULL, status);
            froglet_release(&returned);
        }

        /* The listeners let go when the runtime ends. */
        FROGLET_MAYBE_UNUSED static void froglet_dom_release(void) {
            for (int64_t index = 0; index < froglet_dom_listener_count; index++)
                froglet_release(&froglet_dom_listeners[index]);
            froglet_mem_free(froglet_dom_listeners);
            froglet_dom_listeners = NULL;
            froglet_dom_listener_count = froglet_dom_listener_capacity = froglet_dom_listener_live = 0;
            froglet_mem_free(froglet_dom_listener_index);
            froglet_dom_listener_index = NULL;
            froglet_dom_listener_index_capacity = froglet_dom_listener_index_used = froglet_dom_listener_free_from = 0;
            froglet_trace_depth = 0;
            froglet_trace_sent = 0;
            froglet_dom_host = NULL;
            froglet_dom_context = NULL;
            froglet_dom_document_id = 0;
        }
        #endif

        """;

    /// <summary>
    /// std.platform natively (<c>nativeplatform.name</c> and <c>nativeplatform.form</c>): when the library's host has
    /// attached a page, what its root says in <c>data-platform</c> and <c>data-form-factor</c> (LilyFrame's host sets
    /// them from the device it runs on, so a phone says android and mobile); otherwise, or when the host does not answer,
    /// the operating system the C is compiled for and <c>"desktop"</c>. A host's refusal is not the script's failure:
    /// the build's values stand.
    /// </summary>
    internal static readonly string PlatformRuntime = """
        #ifndef FROGLET_PLATFORM_RT
        #define FROGLET_PLATFORM_RT 1
        #if defined(__ANDROID__)
        #define FROGLET_PLATFORM_SYSTEM "android"
        #elif defined(_WIN32)
        #define FROGLET_PLATFORM_SYSTEM "windows"
        #elif defined(__APPLE__)
        #include <TargetConditionals.h>
        #if TARGET_OS_IPHONE
        #define FROGLET_PLATFORM_SYSTEM "ios"
        #else
        #define FROGLET_PLATFORM_SYSTEM "macos"
        #endif
        #elif defined(__linux__)
        #define FROGLET_PLATFORM_SYSTEM "linux"
        #else
        #define FROGLET_PLATFORM_SYSTEM "unknown"
        #endif

        /* The host asked once, without failing: whether it answered. */
        FROGLET_MAYBE_UNUSED static bool froglet_platform_ask(FrogletDomCall *call, FrogletDomResult *result) {
            memset(result, 0, sizeof *result);
            froglet_dom_host(froglet_dom_context, call, result);
            return result->status == 0;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_platform_text(const char *attribute, const char *fallback,
                FrogletStatus *status) {
            if (froglet_dom_host != NULL) {
                FrogletDomCall call;
                FrogletDomResult result;
                memset(&call, 0, sizeof call);
                call.op = 1u; /* document */
                call.number = -1;
                if (froglet_platform_ask(&call, &result) && result.value > 0) {
                    int64_t document = result.value;
                    memset(&call, 0, sizeof call);
                    call.op = 15u; /* document.documentElement */
                    call.node = document;
                    call.number = -1;
                    if (froglet_platform_ask(&call, &result) && result.value > 0) {
                        int64_t root = result.value;
                        memset(&call, 0, sizeof call);
                        call.op = 47u; /* getAttribute */
                        call.node = root;
                        call.number = -1;
                        call.text = attribute;
                        call.text_length = strlen(attribute);
                        if (froglet_platform_ask(&call, &result) && result.has_text && result.text != NULL &&
                                result.text_length > 0)
                            return froglet_dom_result_text(&result, false, status);
                    }
                }
            }
            FrogletValue out = froglet_null();
            if (froglet_lib_text_from_utf8(fallback, strlen(fallback), &out, status) != 0 && status->code == NULL)
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The platform's name could not be allocated.");
            return out;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_platform_name(FrogletStatus *status) {
            return froglet_platform_text("data-platform", FROGLET_PLATFORM_SYSTEM, status);
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_platform_form(FrogletStatus *status) {
            return froglet_platform_text("data-form-factor", "desktop", status);
        }
        #endif

        """;

    /// <summary>
    /// std.trace natively: <c>mark</c> is operation 180 (<c>text</c> the name, <c>text2</c> the detail), a measure's
    /// begin 181 (<c>text</c> the name) and its end 182, <c>report</c> 183 (<c>text</c> the reason, the answer's
    /// <c>value</c> the Bool). Tracing never fails a script: without a host, with a host that refuses the operation (one
    /// older than the black box), or without memory for the text, a call does nothing and <c>report</c> answers false.
    /// Of nested measures, the 64 innermost are sent, as many as LilyFrame's host keeps open; an end is sent only for a
    /// begin that reached the host, so a begin that did not never ends the measure around it.
    /// </summary>
    internal static readonly string TraceRuntime = """
        #ifndef FROGLET_TRACE_RT
        #define FROGLET_TRACE_RT 1
        #ifdef FROGLET_TRACY
        /* A pending site belongs to the calling worker and crosses the generated helper boundary.
           The name's lifetime is the program's: the compiler emits file names as string literals. */
        FROGLET_UNIT_STATE FROGLET_RT_TLS const char *froglet_trace_file;
        FROGLET_UNIT_STATE FROGLET_RT_TLS uint32_t froglet_trace_line;
        FROGLET_MAYBE_UNUSED static void froglet_trace_measure_site(const char *file, uint32_t line) {
            froglet_trace_file = file;
            froglet_trace_line = line;
        }
        /* An instrumented build (froglet-tracy.h): a String as UTF-8 in a buffer, cut on a code point when it is full. */
        FROGLET_MAYBE_UNUSED static void froglet_trace_utf8(FrogletValue value, char *out, size_t capacity) {
            size_t at = 0;
            if (value.kind == FROGLET_STRING) {
                const FrogletString *text = froglet_as_text(value);
                for (int64_t index = 0; index < text->length; index++) {
                    uint32_t point = froglet_text_unit(text, index);
                    if (point >= 0xD800u && point <= 0xDBFFu && index + 1 < text->length) {
                        uint32_t low = froglet_text_unit(text, index + 1);
                        if (low >= 0xDC00u && low <= 0xDFFFu) {
                            point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
                            index++;
                        }
                    }
                    if (point >= 0xD800u && point <= 0xDFFFu)
                        point = 0xFFFDu;
                    size_t size = point < 0x80u ? 1 : point < 0x800u ? 2 : point < 0x10000u ? 3 : 4;
                    if (at + size >= capacity)
                        break;
                    if (size == 1) {
                        out[at++] = (char)point;
                    } else if (size == 2) {
                        out[at++] = (char)(0xC0u | (point >> 6));
                        out[at++] = (char)(0x80u | (point & 0x3Fu));
                    } else if (size == 3) {
                        out[at++] = (char)(0xE0u | (point >> 12));
                        out[at++] = (char)(0x80u | ((point >> 6) & 0x3Fu));
                        out[at++] = (char)(0x80u | (point & 0x3Fu));
                    } else {
                        out[at++] = (char)(0xF0u | (point >> 18));
                        out[at++] = (char)(0x80u | ((point >> 12) & 0x3Fu));
                        out[at++] = (char)(0x80u | ((point >> 6) & 0x3Fu));
                        out[at++] = (char)(0x80u | (point & 0x3Fu));
                    }
                }
            }
            out[at] = '\0';
        }
        #ifndef FROGLET_TRACY_PROGRAM_FILE
        #define FROGLET_TRACY_PROGRAM_FILE "froglet"
        #endif
        #endif
        #ifdef FROGLET_STANDALONE
        FROGLET_MAYBE_UNUSED static bool froglet_trace_send(uint32_t op, FrogletValue text, FrogletValue text2, int64_t *answer) {
            (void)op;
            (void)text;
            (void)text2;
            (void)answer;
            return false;
        }
        #else
        FROGLET_MAYBE_UNUSED static bool froglet_trace_send(uint32_t op, FrogletValue text, FrogletValue text2, int64_t *answer) {
            if (froglet_dom_host == NULL)
                return false;
            FrogletDomCall call;
            memset(&call, 0, sizeof call);
            call.op = op;
            call.number = -1;
            char *owned[2] = { NULL, NULL };
            size_t length = 0;
            if (text.kind == FROGLET_STRING) {
                owned[0] = froglet_lib_text_to_utf8(text, &length);
                if (owned[0] == NULL)
                    return false;
                call.text = owned[0];
                call.text_length = length;
            }
            if (text2.kind == FROGLET_STRING) {
                owned[1] = froglet_lib_text_to_utf8(text2, &length);
                if (owned[1] == NULL) {
                    free(owned[0]);
                    return false;
                }
                call.text2 = owned[1];
                call.text2_length = length;
            }
            FrogletDomResult result;
            memset(&result, 0, sizeof result);
            froglet_dom_host(froglet_dom_context, &call, &result);
            free(owned[0]);
            free(owned[1]);
            if (answer != NULL)
                *answer = result.value;
            return result.status == 0;
        }
        #endif
        FROGLET_MAYBE_UNUSED static void froglet_trace_mark(FrogletValue name, FrogletValue detail) {
        #ifdef FROGLET_TRACY
            char name_text[121];
            char detail_text[1001];
            froglet_trace_utf8(name, name_text, sizeof name_text);
            froglet_trace_utf8(detail, detail_text, sizeof detail_text);
            froglet_tracy_mark(name_text, detail_text);
        #endif
            (void)froglet_trace_send(180u, name, detail, NULL);
        }
        FROGLET_MAYBE_UNUSED static void froglet_trace_mark_1(FrogletValue name) {
            froglet_trace_mark(name, froglet_null());
        }
        FROGLET_MAYBE_UNUSED static void froglet_trace_begin(FrogletValue name) {
        #ifdef FROGLET_TRACY
            char name_text[121];
            froglet_trace_utf8(name, name_text, sizeof name_text);
            froglet_tracy_measure_begin(name_text,
                froglet_trace_file != NULL ? froglet_trace_file : FROGLET_TRACY_PROGRAM_FILE, froglet_trace_line);
            froglet_trace_file = NULL;
            froglet_trace_line = 0;
        #endif
        #ifndef FROGLET_STANDALONE
            int64_t depth = froglet_trace_depth++;
            if (depth >= 64)
                return;
            uint64_t bit = (uint64_t)1 << depth;
            if (froglet_trace_send(181u, name, froglet_null(), NULL))
                froglet_trace_sent |= bit;
            else
                froglet_trace_sent &= ~bit;
        #else
            (void)name;
        #endif
        }
        FROGLET_MAYBE_UNUSED static void froglet_trace_end(void) {
        #ifdef FROGLET_TRACY
            froglet_tracy_measure_end();
        #endif
        #ifndef FROGLET_STANDALONE
            if (froglet_trace_depth <= 0)
                return;
            int64_t depth = --froglet_trace_depth;
            if (depth >= 64)
                return;
            uint64_t bit = (uint64_t)1 << depth;
            if ((froglet_trace_sent & bit) == 0)
                return;
            froglet_trace_sent &= ~bit;
            (void)froglet_trace_send(182u, froglet_null(), froglet_null(), NULL);
        #endif
        }
        FROGLET_MAYBE_UNUSED static bool froglet_trace_report(FrogletValue reason) {
            int64_t answer = 0;
            return froglet_trace_send(183u, reason, froglet_null(), &answer) && answer != 0;
        }
        /* plot and frame have no page host operation yet (c-abi.md): a profiler's only, nothing without one. */
        FROGLET_MAYBE_UNUSED static void froglet_trace_plot(FrogletValue name, double value) {
        #ifdef FROGLET_TRACY
            char name_text[121];
            froglet_trace_utf8(name, name_text, sizeof name_text);
            froglet_tracy_plot(name_text, value);
        #else
            (void)name;
            (void)value;
        #endif
        }
        FROGLET_MAYBE_UNUSED static void froglet_trace_frame_1(FrogletValue name) {
        #ifdef FROGLET_TRACY
            char name_text[121];
            froglet_trace_utf8(name, name_text, sizeof name_text);
            froglet_tracy_frame(name_text);
        #else
            (void)name;
        #endif
        }
        FROGLET_MAYBE_UNUSED static void froglet_trace_frame(void) {
            froglet_trace_frame_1(froglet_null());
        }
        #endif

        """;

    /// <summary>
    /// std.system natively: every verb is operation 190 of the attached page host (<c>text</c> the verb, <c>text2</c>
    /// its argument), its answer the text. A refusal — no host, a host that does not know the operation, a page not
    /// granted <c>system</c> — fails with FLET3006 and the host's reason, kept as an Error's message is (a status
    /// holds only a message that outlives it; a buffer of its own when memory runs out) and cut to 480 bytes at a
    /// character's start. <c>available</c> asks the verb
    /// of that name and never fails.
    /// </summary>
    internal static readonly string SystemRuntime = """
        #ifndef FROGLET_SYSTEM_RT
        #define FROGLET_SYSTEM_RT 1
        FROGLET_MAYBE_UNUSED static FROGLET_RT_TLS char froglet_system_reason[481];
        FROGLET_MAYBE_UNUSED static void froglet_system_refused(const FrogletDomResult *result, FrogletStatus *status) {
            const char *said = "std.system: the page host refused (it is not granted `system`, or older than std.system).";
            size_t length = strlen(said);
            if (result != NULL && result->has_text && result->text != NULL && result->text_length > 0) {
                said = result->text;
                length = result->text_length;
            }
            if (length > 480) {
                length = 480;
                while (length > 0 && ((unsigned char)said[length] & 0xC0u) == 0x80u)
                    length--;
            }
            /* Kept as an Error's message is, until the entry point after this one returns: a refusal caught still
               says its own reason after the next one. */
            FrogletErrorObject *entry = (FrogletErrorObject *)malloc(sizeof *entry);
            char *kept = (char *)malloc(length + 1);
            if (entry != NULL && kept != NULL) {
                memcpy(kept, said, length);
                kept[length] = '\0';
                entry->value = froglet_null();
                entry->code = "FLET3006";
                entry->message = kept;
                entry->owned_code = NULL;
                entry->owned_message = kept;
                entry->next = froglet_error_objects;
                froglet_error_objects = entry;
                froglet_fail(status, "FLET3006", kept);
                return;
            }
            free(entry);
            free(kept);
            memcpy(froglet_system_reason, said, length);
            froglet_system_reason[length] = '\0';
            froglet_fail(status, "FLET3006", froglet_system_reason);
        }
        /* Operation 190 with the verb and argument as UTF-8: whether the host answered (status 0). */
        FROGLET_MAYBE_UNUSED static bool froglet_system_call(const char *verb, size_t verb_length, const char *argument,
                size_t argument_length, FrogletDomResult *result) {
            FrogletDomCall call;
            memset(&call, 0, sizeof call);
            call.op = 190u;
            call.number = -1;
            call.text = verb;
            call.text_length = verb_length;
            call.text2 = argument;
            call.text2_length = argument_length;
            memset(result, 0, sizeof *result);
            froglet_dom_host(froglet_dom_context, &call, result);
            return result->status == 0;
        }
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_system_ask(FrogletValue verb, FrogletValue argument,
                FrogletStatus *status) {
            if (verb.kind != FROGLET_STRING || argument.kind != FROGLET_STRING) {
                froglet_fail(status, "FLET2005", "std.system: a verb and its argument are Strings.");
                return froglet_null();
            }
            if (froglet_dom_host == NULL) {
                froglet_fail(status, "FLET3006", "std.system: this library is attached to no page host.");
                return froglet_null();
            }
            size_t verb_length = 0, argument_length = 0;
            char *owned_verb = froglet_lib_text_to_utf8(verb, &verb_length);
            char *owned_argument = owned_verb == NULL ? NULL : froglet_lib_text_to_utf8(argument, &argument_length);
            if (owned_argument == NULL) {
                free(owned_verb);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "std.system: the verb or its argument could not be allocated.");
                return froglet_null();
            }
            FrogletDomResult result;
            bool answered = froglet_system_call(owned_verb, verb_length, owned_argument, argument_length, &result);
            free(owned_verb);
            free(owned_argument);
            if (!answered) {
                froglet_system_refused(&result, status);
                return froglet_null();
            }
            return froglet_dom_result_text(&result, false, status);
        }
        FROGLET_MAYBE_UNUSED static bool froglet_system_available(void) {
            FrogletDomResult result;
            return froglet_dom_host != NULL && froglet_system_call("available", 9, "", 0, &result);
        }
        #endif

        """;

    /// <summary>
    /// std.project natively: std.system's runtime for operation 191 (<c>text</c> the verb, <c>text2</c> its argument),
    /// with its own names, buffer and guard. A refusal — no host, a host that does not know the operation, a page not
    /// granted <c>project</c> — fails with FLET3006 and the host's reason.
    /// </summary>
    internal static readonly string ProjectRuntime = SystemRuntime
        .Replace("FROGLET_SYSTEM_RT", "FROGLET_PROJECT_RT", StringComparison.Ordinal)
        .Replace("froglet_system_", "froglet_project_", StringComparison.Ordinal)
        .Replace("call.op = 190u;", "call.op = 191u;", StringComparison.Ordinal)
        .Replace("Operation 190", "Operation 191", StringComparison.Ordinal)
        .Replace("is not granted `system`, or older than std.system", "is not granted `project`, or older than std.project", StringComparison.Ordinal)
        .Replace("std.system:", "std.project:", StringComparison.Ordinal);

    /// <summary>
    /// std.unbound natively: std.system's runtime for operation 192 (<c>text</c> the verb, <c>text2</c> its argument),
    /// with its own names, buffer and guard. A refusal — no host, a host that does not know the operation, an app not
    /// granted <c>unbound</c> — fails with FLET3006 and the host's reason.
    /// </summary>
    internal static readonly string UnboundRuntime = SystemRuntime
        .Replace("FROGLET_SYSTEM_RT", "FROGLET_UNBOUND_RT", StringComparison.Ordinal)
        .Replace("froglet_system_", "froglet_unbound_", StringComparison.Ordinal)
        .Replace("call.op = 190u;", "call.op = 192u;", StringComparison.Ordinal)
        .Replace("Operation 190", "Operation 192", StringComparison.Ordinal)
        .Replace("is not granted `system`, or older than std.system", "is not granted `unbound`, or older than std.unbound", StringComparison.Ordinal)
        .Replace("std.system:", "std.unbound:", StringComparison.Ordinal);

    /// <summary>std.json natively: the reader, its store, and each member (one block, guarded).</summary>
    internal static readonly string JsonRuntime = """
        #ifndef FROGLET_JSON_RT
        #define FROGLET_JSON_RT 1
        #include <errno.h>
        /* A value read from JSON text: its kind (0 null, 1 bool, 2 number, 3 string, 4 array, 5 object), for a bool
         * its value in count, for a container its children (kids[first .. first + count)), for a string or a number
         * its text in bytes, and its name when it is an object's member. */
        typedef struct FrogletJsonNode {
            uint8_t kind;
            uint32_t count;
            uint32_t first;
            uint32_t text;
            uint32_t length;
            uint32_t key;
            uint32_t key_length;
        } FrogletJsonNode;
        #define FROGLET_JSON_MAX_BYTES (32u * 1024u * 1024u)
        #define FROGLET_JSON_MAX_DEPTH 256
        #define FROGLET_JSON_MAX_VALUES 1000000u
        /* What every parse of one call holds together (a value lives until the call returns): without it, a loop
         * parsing the same large text again and again grew the stores past their 32-bit counts, and an offset that
         * wrapped wrote past the byte store. */
        #define FROGLET_JSON_MAX_HELD_BYTES (256u * 1024u * 1024u)
        #define FROGLET_JSON_MAX_HELD_VALUES 4000000u
        FROGLET_MAYBE_UNUSED static FrogletJsonNode *froglet_json_nodes;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_node_count;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_node_capacity;
        FROGLET_MAYBE_UNUSED static uint32_t *froglet_json_kids;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_kid_count;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_kid_capacity;
        FROGLET_MAYBE_UNUSED static uint32_t *froglet_json_scratch;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_scratch_count;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_scratch_capacity;
        FROGLET_MAYBE_UNUSED static uint8_t *froglet_json_bytes;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_byte_count;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_byte_capacity;
        FROGLET_MAYBE_UNUSED static uint32_t froglet_json_generation = 1;
        FROGLET_MAYBE_UNUSED static const FrogletListDef froglet_json_value_list =
            { "List<Json>", FROGLET_NULL, (uint16_t)sizeof(FrogletValue), NULL, true, false };

        /* Every Json read so far is let go: called when an exported call starts, so a value lives for one call. */
        FROGLET_MAYBE_UNUSED static void froglet_json_reset(void) {
            froglet_json_node_count = froglet_json_kid_count = froglet_json_scratch_count = froglet_json_byte_count = 0;
            froglet_json_generation = froglet_json_generation == UINT32_MAX ? 1 : froglet_json_generation + 1;
        }

        FROGLET_MAYBE_UNUSED static void froglet_json_free(void) {
            froglet_mem_free(froglet_json_nodes);
            froglet_mem_free(froglet_json_kids);
            froglet_mem_free(froglet_json_scratch);
            froglet_mem_free(froglet_json_bytes);
            froglet_json_nodes = NULL;
            froglet_json_kids = froglet_json_scratch = NULL;
            froglet_json_bytes = NULL;
            froglet_json_node_capacity = froglet_json_kid_capacity = froglet_json_scratch_capacity = froglet_json_byte_capacity = 0;
            froglet_json_reset();
        }

        static bool froglet_json_grow(void **array, uint32_t *capacity, uint32_t needed, size_t element) {
            if (needed <= *capacity)
                return true;
            uint32_t grown = *capacity < 64 ? 64 : *capacity;
            while (grown < needed)
                grown = grown > UINT32_MAX / 2 ? needed : grown * 2;
            void *next = froglet_mem_realloc(*array, (size_t)grown * element);
            if (next == NULL)
                return false;
            *array = next;
            *capacity = grown;
            return true;
        }

        typedef struct FrogletJsonReader {
            const uint8_t *text;
            size_t length;
            size_t at;
            uint32_t values;
            const char *error;
        } FrogletJsonReader;

        static void froglet_json_space(FrogletJsonReader *reader) {
            while (reader->at < reader->length) {
                uint8_t c = reader->text[reader->at];
                if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                    return;
                reader->at++;
            }
        }

        static bool froglet_json_put(const uint8_t *bytes, uint32_t length) {
            if (!froglet_json_grow((void **)&froglet_json_bytes, &froglet_json_byte_capacity,
                    froglet_json_byte_count + length, 1))
                return false;
            memcpy(froglet_json_bytes + froglet_json_byte_count, bytes, length);
            froglet_json_byte_count += length;
            return true;
        }

        static bool froglet_json_put_point(uint32_t point) {
            uint8_t out[4];
            uint32_t size;
            if (point < 0x80u) { out[0] = (uint8_t)point; size = 1; }
            else if (point < 0x800u) { out[0] = (uint8_t)(0xC0u | (point >> 6)); out[1] = (uint8_t)(0x80u | (point & 0x3Fu)); size = 2; }
            else if (point < 0x10000u) { out[0] = (uint8_t)(0xE0u | (point >> 12)); out[1] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu)); out[2] = (uint8_t)(0x80u | (point & 0x3Fu)); size = 3; }
            else { out[0] = (uint8_t)(0xF0u | (point >> 18)); out[1] = (uint8_t)(0x80u | ((point >> 12) & 0x3Fu)); out[2] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu)); out[3] = (uint8_t)(0x80u | (point & 0x3Fu)); size = 4; }
            return froglet_json_put(out, size);
        }

        static int froglet_json_hex(FrogletJsonReader *reader) {
            if (reader->length - reader->at < 4)
                return -1;
            int value = 0;
            for (int index = 0; index < 4; index++) {
                uint8_t c = reader->text[reader->at + (size_t)index];
                int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (digit < 0)
                    return -1;
                value = value * 16 + digit;
            }
            reader->at += 4;
            return value;
        }

        /* A string at reader->at (its opening quote), decoded into bytes: its offset and length. */
        static bool froglet_json_string(FrogletJsonReader *reader, uint32_t *offset, uint32_t *length) {
            reader->at++;
            *offset = froglet_json_byte_count;
            for (;;) {
                if (reader->at >= reader->length) { reader->error = "an unterminated string"; return false; }
                uint8_t c = reader->text[reader->at];
                if (c == '"') { reader->at++; break; }
                if (c < 0x20u) { reader->error = "a control character in a string"; return false; }
                if (c != '\\') {
                    size_t start = reader->at;
                    while (reader->at < reader->length && reader->text[reader->at] != '"' &&
                            reader->text[reader->at] != '\\' && reader->text[reader->at] >= 0x20u)
                        reader->at++;
                    if (!froglet_json_put(reader->text + start, (uint32_t)(reader->at - start))) { reader->error = "out of memory"; return false; }
                    continue;
                }
                if (reader->at + 1 >= reader->length) { reader->error = "a bad escape"; return false; }
                uint8_t e = reader->text[reader->at + 1];
                reader->at += 2;
                uint32_t point;
                switch (e) {
                    case '"': point = '"'; break;
                    case '\\': point = '\\'; break;
                    case '/': point = '/'; break;
                    case 'b': point = 8; break;
                    case 'f': point = 12; break;
                    case 'n': point = 10; break;
                    case 'r': point = 13; break;
                    case 't': point = 9; break;
                    case 'u': {
                        int unit = froglet_json_hex(reader);
                        if (unit < 0) { reader->error = "a bad \\u escape"; return false; }
                        point = (uint32_t)unit;
                        if (point >= 0xD800u && point <= 0xDBFFu) {
                            size_t save = reader->at;
                            if (reader->length - reader->at >= 6 && reader->text[reader->at] == '\\' && reader->text[reader->at + 1] == 'u') {
                                reader->at += 2;
                                int low = froglet_json_hex(reader);
                                if (low >= 0xDC00 && low <= 0xDFFF) {
                                    point = 0x10000u + ((point - 0xD800u) << 10) + ((uint32_t)low - 0xDC00u);
                                    break;
                                }
                                reader->at = save;
                            }
                            point = 0xFFFDu;
                        } else if (point >= 0xDC00u && point <= 0xDFFFu) {
                            point = 0xFFFDu;
                        }
                        break;
                    }
                    default:
                        reader->error = "a bad escape";
                        return false;
                }
                if (!froglet_json_put_point(point)) { reader->error = "out of memory"; return false; }
            }
            *length = froglet_json_byte_count - *offset;
            return true;
        }

        static bool froglet_json_literal(FrogletJsonReader *reader, const char *word) {
            size_t size = strlen(word);
            if (reader->length - reader->at < size || memcmp(reader->text + reader->at, word, size) != 0)
                return false;
            reader->at += size;
            return true;
        }

        static uint32_t froglet_json_new_node(FrogletJsonReader *reader, uint8_t kind) {
            if (++reader->values > FROGLET_JSON_MAX_VALUES) { reader->error = "more than a million values"; return UINT32_MAX; }
            if (froglet_json_node_count >= FROGLET_JSON_MAX_HELD_VALUES) {
                reader->error = "more than 4000000 values read in one call";
                return UINT32_MAX;
            }
            if (!froglet_json_grow((void **)&froglet_json_nodes, &froglet_json_node_capacity, froglet_json_node_count + 1,
                    sizeof(FrogletJsonNode))) { reader->error = "out of memory"; return UINT32_MAX; }
            FrogletJsonNode *node = &froglet_json_nodes[froglet_json_node_count];
            memset(node, 0, sizeof *node);
            node->kind = kind;
            return froglet_json_node_count++;
        }

        static bool froglet_json_scratch_push(FrogletJsonReader *reader, uint32_t index) {
            if (!froglet_json_grow((void **)&froglet_json_scratch, &froglet_json_scratch_capacity,
                    froglet_json_scratch_count + 1, sizeof(uint32_t))) { reader->error = "out of memory"; return false; }
            froglet_json_scratch[froglet_json_scratch_count++] = index;
            return true;
        }

        /* A container's children, gathered on the scratch stack while it was read, moved to kids together. */
        static bool froglet_json_close(FrogletJsonReader *reader, uint32_t node, uint32_t mark) {
            uint32_t count = froglet_json_scratch_count - mark;
            if (!froglet_json_grow((void **)&froglet_json_kids, &froglet_json_kid_capacity, froglet_json_kid_count + count,
                    sizeof(uint32_t))) { reader->error = "out of memory"; return false; }
            /* (An empty container moves nothing: the stores may not exist yet, and a null pointer takes no offset.) */
            if (count > 0)
                memcpy(froglet_json_kids + froglet_json_kid_count, froglet_json_scratch + mark, (size_t)count * sizeof(uint32_t));
            froglet_json_nodes[node].first = froglet_json_kid_count;
            froglet_json_nodes[node].count = count;
            froglet_json_kid_count += count;
            froglet_json_scratch_count = mark;
            return true;
        }

        static uint32_t froglet_json_value(FrogletJsonReader *reader, int depth) {
            if (depth > FROGLET_JSON_MAX_DEPTH) { reader->error = "nested deeper than 256 levels"; return UINT32_MAX; }
            froglet_json_space(reader);
            if (reader->at >= reader->length) { reader->error = "a value expected"; return UINT32_MAX; }
            uint8_t c = reader->text[reader->at];
            if (c == '{' || c == '[') {
                bool object = c == '{';
                uint32_t node = froglet_json_new_node(reader, object ? 5 : 4);
                if (node == UINT32_MAX)
                    return node;
                uint32_t mark = froglet_json_scratch_count;
                reader->at++;
                froglet_json_space(reader);
                if (reader->at < reader->length && reader->text[reader->at] == (object ? '}' : ']')) {
                    reader->at++;
                    return froglet_json_close(reader, node, mark) ? node : UINT32_MAX;
                }
                for (;;) {
                    uint32_t key = 0, key_length = 0;
                    if (object) {
                        froglet_json_space(reader);
                        if (reader->at >= reader->length || reader->text[reader->at] != '"') { reader->error = "a name expected"; return UINT32_MAX; }
                        if (!froglet_json_string(reader, &key, &key_length))
                            return UINT32_MAX;
                        froglet_json_space(reader);
                        if (reader->at >= reader->length || reader->text[reader->at] != ':') { reader->error = "':' expected"; return UINT32_MAX; }
                        reader->at++;
                    }
                    uint32_t child = froglet_json_value(reader, depth + 1);
                    if (child == UINT32_MAX)
                        return child;
                    froglet_json_nodes[child].key = key;
                    froglet_json_nodes[child].key_length = key_length;
                    if (!froglet_json_scratch_push(reader, child))
                        return UINT32_MAX;
                    froglet_json_space(reader);
                    if (reader->at < reader->length && reader->text[reader->at] == ',') { reader->at++; continue; }
                    if (reader->at < reader->length && reader->text[reader->at] == (object ? '}' : ']')) {
                        reader->at++;
                        return froglet_json_close(reader, node, mark) ? node : UINT32_MAX;
                    }
                    reader->error = object ? "',' or '}' expected" : "',' or ']' expected";
                    return UINT32_MAX;
                }
            }
            if (c == '"') {
                uint32_t node = froglet_json_new_node(reader, 3);
                if (node == UINT32_MAX)
                    return node;
                uint32_t offset, length;
                if (!froglet_json_string(reader, &offset, &length))
                    return UINT32_MAX;
                froglet_json_nodes[node].text = offset;
                froglet_json_nodes[node].length = length;
                return node;
            }
            if (froglet_json_literal(reader, "true") || froglet_json_literal(reader, "false")) {
                uint32_t node = froglet_json_new_node(reader, 1);
                if (node != UINT32_MAX)
                    froglet_json_nodes[node].count = reader->text[reader->at - 1] == 'e' && reader->text[reader->at - 2] == 'u' ? 1u : 0u;
                return node;
            }
            if (froglet_json_literal(reader, "null"))
                return froglet_json_new_node(reader, 0);
            /* A number: -?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)? */
            size_t start = reader->at, at = reader->at;
            if (at < reader->length && reader->text[at] == '-')
                at++;
            if (at < reader->length && reader->text[at] == '0') {
                at++;
            } else if (at < reader->length && reader->text[at] >= '1' && reader->text[at] <= '9') {
                while (at < reader->length && reader->text[at] >= '0' && reader->text[at] <= '9')
                    at++;
            } else {
                reader->error = "a value expected";
                return UINT32_MAX;
            }
            if (at < reader->length && reader->text[at] == '.') {
                size_t digits = ++at;
                while (at < reader->length && reader->text[at] >= '0' && reader->text[at] <= '9')
                    at++;
                if (at == digits) { reader->error = "a digit expected"; return UINT32_MAX; }
            }
            if (at < reader->length && (reader->text[at] == 'e' || reader->text[at] == 'E')) {
                at++;
                if (at < reader->length && (reader->text[at] == '+' || reader->text[at] == '-'))
                    at++;
                size_t digits = at;
                while (at < reader->length && reader->text[at] >= '0' && reader->text[at] <= '9')
                    at++;
                if (at == digits) { reader->error = "a digit expected"; return UINT32_MAX; }
            }
            uint32_t node = froglet_json_new_node(reader, 2);
            if (node == UINT32_MAX)
                return node;
            froglet_json_nodes[node].text = froglet_json_byte_count;
            froglet_json_nodes[node].length = (uint32_t)(at - start);
            if (!froglet_json_put(reader->text + start, (uint32_t)(at - start))) { reader->error = "out of memory"; return UINT32_MAX; }
            reader->at = at;
            return node;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_handle(uint32_t node) {
            FrogletValue value = froglet_null();
            value.payload.bits = ((uint64_t)froglet_json_generation << 32) | node;
            value.kind = FROGLET_HANDLE;
            value.auxiliary = 8;
            return value;
        }

        static const FrogletJsonNode *froglet_json_node(FrogletValue value, FrogletStatus *status) {
            if (value.kind == FROGLET_NULL) {
                froglet_fail(status, "FLET3304", "The receiver of a Json call is null.");
                return NULL;
            }
            if (value.kind != FROGLET_HANDLE || value.auxiliary != 8) {
                froglet_fail(status, "FLET2005", "A Json call was given a value of another type.");
                return NULL;
            }
            uint32_t node = (uint32_t)(value.payload.bits & 0xFFFFFFFFu);
            if ((uint32_t)(value.payload.bits >> 32) != froglet_json_generation || node >= froglet_json_node_count) {
                froglet_fail(status, "FLET3302", "A Json value lives until the call from the host that read it returns.");
                return NULL;
            }
            return &froglet_json_nodes[node];
        }

        static FrogletValue froglet_json_text_of(uint32_t offset, uint32_t length, FrogletStatus *status) {
            FrogletValue out = froglet_null();
            if (froglet_lib_text_from_utf8(length > 0 ? (const char *)froglet_json_bytes + offset : "", length, &out, status) != 0 &&
                    status->code == NULL)
                froglet_fail(status, "FLET3303", "The JSON text is not UTF-8.");
            return out;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_parse(FrogletValue text, FrogletStatus *status) {
            if (text.kind != FROGLET_STRING) {
                froglet_fail(status, "FLET2005", "parse expects a String.");
                return froglet_null();
            }
            size_t length = 0;
            char *utf8 = froglet_lib_text_to_utf8(text, &length);
            if (utf8 == NULL) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The JSON text could not be copied.");
                return froglet_null();
            }
            if (length > FROGLET_JSON_MAX_BYTES) {
                free(utf8);
                froglet_fail(status, "FLET3303", "The JSON text is longer than 33554432 bytes.");
                return froglet_null();
            }
            /* (A text's strings, names and numbers take at most its length once decoded.) */
            if ((uint64_t)froglet_json_byte_count + length > FROGLET_JSON_MAX_HELD_BYTES) {
                free(utf8);
                froglet_fail(status, "FLET3303", "The JSON read in one call holds more than 268435456 bytes.");
                return froglet_null();
            }
            uint32_t nodes = froglet_json_node_count, kids = froglet_json_kid_count, bytes = froglet_json_byte_count;
            FrogletJsonReader reader = { (const uint8_t *)utf8, length, 0, 0, NULL };
            uint32_t root = froglet_json_value(&reader, 1);
            if (root != UINT32_MAX) {
                froglet_json_space(&reader);
                if (reader.at != reader.length) {
                    reader.error = "text after the value";
                    root = UINT32_MAX;
                }
            }
            free(utf8);
            if (root == UINT32_MAX) {
                froglet_json_node_count = nodes;
                froglet_json_kid_count = kids;
                froglet_json_byte_count = bytes;
                froglet_json_scratch_count = 0;
                static char message[96];
                snprintf(message, sizeof message, "Not JSON: %s at %zu.", reader.error, reader.at);
                froglet_fail(status, "FLET3303", message);
                return froglet_null();
            }
            return froglet_json_handle(root);
        }

        /* parse, its FLET3303 answered as null (parse has already given back what it held); any other failure stays one. */
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_try_parse(FrogletValue text, FrogletStatus *status) {
            FrogletValue value = froglet_json_parse(text, status);
            if (status->code != NULL && strcmp(status->code, "FLET3303") == 0) {
                status->code = NULL;
                status->message = NULL;
                return froglet_null();
            }
            return value;
        }

        /* The last member with this name: a repeated name keeps its last value. */
        static int64_t froglet_json_find(const FrogletJsonNode *node, FrogletValue key, FrogletStatus *status) {
            if (node->kind != 5)
                return -1;
            size_t length = 0;
            char *name = froglet_lib_text_to_utf8(key, &length);
            if (name == NULL) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A name could not be copied.");
                return -1;
            }
            int64_t found = -1;
            for (uint32_t index = node->count; index-- > 0;) {
                const FrogletJsonNode *child = &froglet_json_nodes[froglet_json_kids[node->first + index]];
                if (child->key_length == length && memcmp(froglet_json_bytes + child->key, name, length) == 0) {
                    found = froglet_json_kids[node->first + index];
                    break;
                }
            }
            free(name);
            return found;
        }

        /* Whether member `index` of an object is the first with its name (keys and length count names once). */
        static bool froglet_json_first_name(const FrogletJsonNode *node, uint32_t index) {
            const FrogletJsonNode *member = &froglet_json_nodes[froglet_json_kids[node->first + index]];
            for (uint32_t before = 0; before < index; before++) {
                const FrogletJsonNode *other = &froglet_json_nodes[froglet_json_kids[node->first + before]];
                if (other->key_length == member->key_length &&
                        memcmp(froglet_json_bytes + other->key, froglet_json_bytes + member->key, member->key_length) == 0)
                    return false;
            }
            return true;
        }

        /* For each member of an object, whether it is the first with its name: through a table of the names seen, so
         * that keys and length over an object of a million members take linear time, not a million squared. NULL when
         * it could not be allocated (the caller fails). */
        static bool *froglet_json_firsts(const FrogletJsonNode *node) {
            uint32_t count = node->count;
            bool *first = (bool *)froglet_mem_alloc(count > 0 ? count : 1);
            if (first == NULL || count == 0)
                return first;
            if (count <= 8) {
                for (uint32_t index = 0; index < count; index++)
                    first[index] = froglet_json_first_name(node, index);
                return first;
            }
            uint32_t size = 16;
            while (size < count * 2u)
                size *= 2;
            uint32_t *slots = (uint32_t *)froglet_mem_calloc(size, sizeof(uint32_t));
            if (slots == NULL) {
                froglet_mem_free(first);
                return NULL;
            }
            for (uint32_t index = 0; index < count; index++) {
                const FrogletJsonNode *member = &froglet_json_nodes[froglet_json_kids[node->first + index]];
                const uint8_t *name = member->key_length > 0 ? froglet_json_bytes + member->key : NULL;
                uint32_t hash = 2166136261u;
                for (uint32_t at = 0; at < member->key_length; at++)
                    hash = (hash ^ name[at]) * 16777619u;
                first[index] = true;
                for (uint32_t slot = hash & (size - 1);; slot = (slot + 1) & (size - 1)) {
                    if (slots[slot] == 0) {
                        slots[slot] = index + 1;
                        break;
                    }
                    const FrogletJsonNode *other = &froglet_json_nodes[froglet_json_kids[node->first + slots[slot] - 1]];
                    if (other->key_length == member->key_length &&
                            (member->key_length == 0 || memcmp(froglet_json_bytes + other->key, name, member->key_length) == 0)) {
                        first[index] = false;
                        break;
                    }
                }
            }
            froglet_mem_free(slots);
            return first;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_get(FrogletValue json, FrogletValue key, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL)
                return froglet_null();
            int64_t found = froglet_json_find(node, key, status);
            return found < 0 ? froglet_null() : froglet_json_handle((uint32_t)found);
        }

        FROGLET_MAYBE_UNUSED static bool froglet_json_has(FrogletValue json, FrogletValue key, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            return node != NULL && froglet_json_find(node, key, status) >= 0;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_at(FrogletValue json, int64_t index, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL || node->kind != 4 || index < 0 || index >= (int64_t)node->count)
                return froglet_null();
            return froglet_json_handle(froglet_json_kids[node->first + (uint32_t)index]);
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_keys(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL)
                return froglet_null();
            uint32_t count = node->kind == 5 ? node->count : 0;
            FrogletValue list = froglet_list_new(&froglet_json_value_list, count, status);
            if (status->code != NULL)
                return froglet_null();
            FrogletValue *items = (FrogletValue *)froglet_as_list(list)->items;
            int64_t written = 0;
            bool *firsts = count > 0 ? froglet_json_firsts(node) : NULL;
            if (count > 0 && firsts == NULL) {
                froglet_release(&list);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An object's names could not be gathered.");
                return froglet_null();
            }
            for (uint32_t index = 0; index < count; index++) {
                node = &froglet_json_nodes[(uint32_t)(json.payload.bits & 0xFFFFFFFFu)];
                if (!firsts[index])
                    continue;
                const FrogletJsonNode *member = &froglet_json_nodes[froglet_json_kids[node->first + index]];
                items[written] = froglet_json_text_of(member->key, member->key_length, status);
                if (status->code != NULL)
                    break;
                written++;
            }
            froglet_mem_free(firsts);
            froglet_as_list(list)->count = written;
            if (status->code != NULL) {
                froglet_release(&list);
                return froglet_null();
            }
            return list;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_items(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL)
                return froglet_null();
            uint32_t count = node->kind == 4 ? node->count : 0;
            FrogletValue list = froglet_list_new(&froglet_json_value_list, count, status);
            if (status->code != NULL)
                return froglet_null();
            FrogletValue *items = (FrogletValue *)froglet_as_list(list)->items;
            for (uint32_t index = 0; index < count; index++)
                items[index] = froglet_json_handle(froglet_json_kids[node->first + index]);
            froglet_as_list(list)->count = count;
            return list;
        }

        FROGLET_MAYBE_UNUSED static int64_t froglet_json_length(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL)
                return 0;
            if (node->kind == 4)
                return node->count;
            if (node->kind == 5) {
                if (node->count == 0)
                    return 0;
                bool *firsts = froglet_json_firsts(node);
                if (firsts == NULL) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An object's names could not be gathered.");
                    return 0;
                }
                int64_t names = 0;
                for (uint32_t index = 0; index < node->count; index++)
                    names += firsts[index] ? 1 : 0;
                froglet_mem_free(firsts);
                return names;
            }
            if (node->kind == 3) {
                /* UTF-16 units, as a Froglet String counts them. */
                int64_t units = 0;
                for (uint32_t index = 0; index < node->length; index++) {
                    uint8_t c = froglet_json_bytes[node->text + index];
                    units += (c & 0xC0u) == 0x80u ? 0 : c >= 0xF0u ? 2 : 1;
                }
                return units;
            }
            return 0;
        }

        static FrogletValue froglet_json_word(const char *word, FrogletStatus *status) {
            FrogletValue out = froglet_null();
            froglet_lib_text_from_utf8(word, strlen(word), &out, status);
            return out;
        }

        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_text(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL)
                return froglet_null();
            if (node->kind == 0)
                return froglet_json_word("null", status);
            if (node->kind == 1)
                return froglet_json_word(node->count ? "true" : "false", status);
            if (node->kind == 2 || node->kind == 3)
                return froglet_json_text_of(node->text, node->length, status);
            return froglet_text_empty();
        }

        FROGLET_MAYBE_UNUSED static int64_t froglet_json_int(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL || node->kind != 2)
                return 0;
            char digits[64];
            const char *text = (const char *)froglet_json_bytes + node->text;
            bool integer = true;
            for (uint32_t index = 0; index < node->length; index++)
                if (text[index] == '.' || text[index] == 'e' || text[index] == 'E')
                    integer = false;
            if (integer && node->length < sizeof digits) {
                memcpy(digits, text, node->length);
                digits[node->length] = '\0';
                errno = 0;
                long long value = strtoll(digits, NULL, 10);
                return errno == ERANGE ? 0 : (int64_t)value;
            }
            char *copy = (char *)froglet_mem_alloc((size_t)node->length + 1);
            if (copy == NULL) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A number could not be copied.");
                return 0;
            }
            memcpy(copy, text, node->length);
            copy[node->length] = '\0';
            double value = trunc(strtod(copy, NULL));
            froglet_mem_free(copy);
            return value > -9223372036854775808.0 && value < 9223372036854775808.0 ? (int64_t)value : 0;
        }

        /* A number's value: strtod's nearest double (HUGE_VAL past the range, as .NET's double.Parse and
           JavaScript's Number give an infinity); 0 for anything else. */
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_float(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            if (node == NULL || node->kind != 2)
                return froglet_from_f64(0.0);
            char digits[64];
            const char *text = (const char *)froglet_json_bytes + node->text;
            char *copy = node->length < sizeof digits ? digits : (char *)froglet_mem_alloc((size_t)node->length + 1);
            if (copy == NULL) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A number could not be copied.");
                return froglet_null();
            }
            memcpy(copy, text, node->length);
            copy[node->length] = '\0';
            double value = strtod(copy, NULL);
            if (copy != digits)
                froglet_mem_free(copy);
            return froglet_from_f64(value);
        }

        FROGLET_MAYBE_UNUSED static bool froglet_json_bool(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            return node != NULL && node->kind == 1 && node->count != 0;
        }

        static int froglet_json_kind(FrogletValue json, FrogletStatus *status) {
            const FrogletJsonNode *node = froglet_json_node(json, status);
            return node == NULL ? -1 : node->kind;
        }
        FROGLET_MAYBE_UNUSED static bool froglet_json_is_null(FrogletValue json, FrogletStatus *status) { return froglet_json_kind(json, status) == 0; }
        FROGLET_MAYBE_UNUSED static bool froglet_json_is_number(FrogletValue json, FrogletStatus *status) { return froglet_json_kind(json, status) == 2; }
        FROGLET_MAYBE_UNUSED static bool froglet_json_is_string(FrogletValue json, FrogletStatus *status) { return froglet_json_kind(json, status) == 3; }
        FROGLET_MAYBE_UNUSED static bool froglet_json_is_array(FrogletValue json, FrogletStatus *status) { return froglet_json_kind(json, status) == 4; }
        FROGLET_MAYBE_UNUSED static bool froglet_json_is_object(FrogletValue json, FrogletStatus *status) { return froglet_json_kind(json, status) == 5; }

        /* A String as a JSON string, quotes included, escaped as JSON.stringify escapes it. */
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_json_quote(FrogletValue text, FrogletStatus *status) {
            if (text.kind != FROGLET_STRING) {
                froglet_fail(status, "FLET2005", "quote expects a String.");
                return froglet_null();
            }
            size_t length = 0;
            char *utf8 = froglet_lib_text_to_utf8(text, &length);
            char *out = utf8 == NULL || length > SIZE_MAX / 6 - 2 ? NULL : (char *)froglet_mem_alloc(length * 6 + 2);
            if (out == NULL) {
                free(utf8);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A quoted string could not be allocated.");
                return froglet_null();
            }
            size_t at = 0;
            out[at++] = '"';
            for (size_t index = 0; index < length; index++) {
                unsigned char c = (unsigned char)utf8[index];
                switch (c) {
                    case '"': out[at++] = '\\'; out[at++] = '"'; break;
                    case '\\': out[at++] = '\\'; out[at++] = '\\'; break;
                    case '\b': out[at++] = '\\'; out[at++] = 'b'; break;
                    case '\f': out[at++] = '\\'; out[at++] = 'f'; break;
                    case '\n': out[at++] = '\\'; out[at++] = 'n'; break;
                    case '\r': out[at++] = '\\'; out[at++] = 'r'; break;
                    case '\t': out[at++] = '\\'; out[at++] = 't'; break;
                    default:
                        if (c < 0x20u) {
                            static const char hex[] = "0123456789abcdef";
                            out[at++] = '\\'; out[at++] = 'u'; out[at++] = '0'; out[at++] = '0';
                            out[at++] = hex[c >> 4]; out[at++] = hex[c & 15u];
                        } else {
                            out[at++] = (char)c;
                        }
                        break;
                }
            }
            out[at++] = '"';
            free(utf8);
            FrogletValue result = froglet_null();
            froglet_lib_text_from_utf8(out, at, &result, status);
            froglet_mem_free(out);
            return result;
        }
        #endif

        """;
}
