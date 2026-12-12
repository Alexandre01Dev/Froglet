using System.Text;
using Froglet.StandardLibrary.Dom;

namespace Froglet.Tests.FletVm;

/// <summary>
/// Tools/FletVm/StandardLibrary/PageDomModule.flet, rendered from <see cref="DomApi.Members"/>: std.dom for a page
/// script's bytecode that FletVm runs inside its std.dom runner (Tools/FletVm/PageDom.flet). Each native the bytecode
/// names, <c>"std.dom." + the member's flat name</c>, is the id 1000 plus the member's index, and its call is the same
/// member of the runner's own std.dom, which the host attached as it attaches a native page script's. The file is
/// generated so that it follows DomApi: <see cref="FletVmPageDomTests.TheModuleFollowsDomApi"/> fails when it is stale,
/// and writes it again when <see cref="WriteVariable"/> is set.
/// </summary>
internal static class PageDomModuleSource
{
    /// <summary>The first member's id: StandardFletModule's are below.</summary>
    public const int FirstId = 1000;

    /// <summary>Set to 1, the test writes the file instead of comparing it.</summary>
    public const string WriteVariable = "FLETVM_WRITE_PAGE_DOM";

    /// <summary>The members the compiler synthesizes (FletDomSynthesis): a bytecode never calls them, and their values
    /// (a record, a list and functions of the page's) have no meaning in the runner's own std.dom.</summary>
    private static readonly HashSet<string> Synthesized = ["bind", "list"];

    public static string RelativePath => Path.Combine("Tools", "FletVm", "StandardLibrary", "PageDomModule.flet");

    public static string Render()
    {
        IReadOnlyList<DomMember> members = DomApi.Members;
        StringBuilder s = new();
        s.Append("""
            // GENERATED from Froglet/StandardLibrary/Dom/DomApi.cs by Tests/Froglet.Tests/FletVm/PageDomModuleSource.cs: do not
            // edit. FletVmPageDomTests.TheModuleFollowsDomApi fails when this file is stale; run it with FLETVM_WRITE_PAGE_DOM=1
            // to write it again.
            //
            // std.dom for a page script's bytecode run by FletVm inside its std.dom runner (PageDom.flet, built with frog build
            // --lib as fletvm_dom): each native the bytecode names, "std.dom." + a DomApi member's flat name (the receiver
            // first, then the arguments), calls the same member of the runner's own std.dom, which the host attached as it
            // attaches a native page script's (c-abi.md). A page's functions given to the page (listeners, timers, onMessage)
            // are wrapped in functions of the runner that call them on the page's machine; a listener's wrapper is kept by the
            // closure's serial, so that removeEventListener names the function addEventListener added. A failure of the page
            // call (the host's FLET3304, FLET3305, a value of the wrong type) is the page's, with its code.
            include std.dom;
            import Runtime.FletVirtualMachine.{FletVirtualMachine, FletExecutionResult, IFletHostModule};
            import Runtime.Values.{FletList, FletClosure, FletRuntimeError};
            import StandardLibrary.StandardFletModule.{StandardFletModule};

            """);
        s.Append('\n');

        // The ids.
        s.AppendLine("/// The id of a std.dom native: 1000 plus its DomApi member's index; -2 for one the runner cannot call.");
        s.AppendLine("fun domFunctionId(qualifiedName: String): Int {");
        s.AppendLine("    match (qualifiedName) {");
        HashSet<string> names = new(StringComparer.Ordinal);
        for (int index = 0; index < members.Count; index++)
        {
            DomMember member = members[index];
            string name = DomApi.ModuleName + "." + member.FlatName;
            if (!names.Add(name))
                throw new InvalidOperationException($"Two DomApi members are the native {name}.");
            int id = IsSynthesized(member) ? -2 : FirstId + index;
            s.Append("        \"").Append(name).Append("\" => { return ").Append(id).AppendLine("; }");
        }
        s.AppendLine("        _ => { return -1; }");
        s.AppendLine("    }");
        s.AppendLine("}");
        s.AppendLine();

        // A function per receiver type, called for the runs of ids of that type.
        List<(int Start, int End, string Type)> runs = [];
        for (int index = 0; index < members.Count; index++)
        {
            string type = members[index].Type;
            if (runs.Count > 0 && runs[^1].Type == type && runs[^1].End == index)
                runs[^1] = (runs[^1].Start, index + 1, type);
            else
                runs.Add((index, index + 1, type));
        }

        s.Append("""
            /// What a page's machine answers for a call of the page: fails with the page's error, so that the host sees the
            /// call fail (a listener's error on its console, start's as the page's failure).
            fun callPage(vm: FletVirtualMachine, closure: FletClosure, arguments: List<Any?>) {
                FletExecutionResult result = vm.invokeClosure(closure, arguments);
                if (!result.isSuccess) {
                    FletRuntimeError? error = result.error;
                    if (error != null) {
                        throw Error(error.code, error.message);
                    }
                    throw Error("FLETVM05", "the page's function failed");
                }
            }

            /// A page's function the runner calls on a timer: fun().
            fun timerCallback(vm: FletVirtualMachine, value: Any?): Any {
                FletClosure closure = value as FletClosure;
                Any callback = fun() {
                    List<Any?> arguments = [];
                    callPage(vm, closure, arguments);
                };
                return callback;
            }

            /// A page's onMessage listener: fun(channel: String, payload: String).
            fun messageListener(vm: FletVirtualMachine, value: Any?): Any {
                FletClosure closure = value as FletClosure;
                Any listener = fun(channel: String, payload: String) {
                    List<Any?> arguments = [channel, payload];
                    callPage(vm, closure, arguments);
                };
                return listener;
            }

            export class PageDomModule : IFletHostModule {
                var standard: StandardFletModule;
                /// Where the runner's listener for each page listener added is in `listeners`, by the page closure's serial
                /// (a native field holds scalars in a map, any value in a list; a field initializer types the map, where
                /// `Map<Int, Int>()` makes one the native field refuses).
                var listenerSlots: Map<Int, Int> = {};
                /// The runner's listeners; null where one was removed.
                var listeners: List<Any?> = [];

                init(standard: StandardFletModule) {
                    this.standard = standard;
                }

                fun resolveFunction(qualifiedName: String): Int {
                    Int id = domFunctionId(qualifiedName);
                    if (id != -1) {
                        return id;
                    }
                    return this.standard.resolveFunction(qualifiedName);
                }

                fun resolveMember(typeName: String, name: String, isProperty: Bool): Int {
                    return this.standard.resolveMember(typeName, name, isProperty);
                }

                fun memberMinimumArguments(id: Int): Int {
                    return this.standard.memberMinimumArguments(id);
                }

                fun memberMaximumArguments(id: Int): Int {
                    return this.standard.memberMaximumArguments(id);
                }

                fun memberQualifiedName(id: Int): String {
                    return this.standard.memberQualifiedName(id);
                }

                fun callMember(vm: FletVirtualMachine, id: Int, arguments: List<Any?>): Any? {
                    return this.standard.callMember(vm, id, arguments);
                }

                fun callFunction(vm: FletVirtualMachine, id: Int, arguments: List<Any?>): Any? {
                    if (id < 1000) {
                        return this.standard.callFunction(vm, id, arguments);
                    }
                    try {
                        return this.callDom(vm, id, arguments);
                    } catch (error: Error) {
                        return vm.fail(error.code, error.message);
                    }
                }

                /// The runner's listener for a page's listener: the one added before for the same closure, else a new one.
                fun eventListener(vm: FletVirtualMachine, value: Any?): Any {
                    FletClosure closure = value as FletClosure;
                    if (this.listenerSlots.containsKey(closure.serial)) {
                        return this.listeners[this.listenerSlots[closure.serial]] as Any;
                    }
                    Any listener = fun(e: Event) {
                        List<Any?> arguments = [e];
                        callPage(vm, closure, arguments);
                    };
                    this.listenerSlots[closure.serial] = this.listeners.length;
                    this.listeners.add(listener);
                    return listener;
                }

                /// A List<Element> of the runner's as a list of the page's machine.
                fun elements(vm: FletVirtualMachine, items: List<Element>): FletList {
                    List<Any?> values = [];
                    for (item in items) {
                        values.add(item);
                    }
                    return vm.newList(values);
                }

                fun unsupported(vm: FletVirtualMachine, id: Int): Any? {
                    return vm.fail("FLETVM02", "std.dom's native ${id} is not supported by this virtual machine.");
                }

            """);
        s.Append('\n');

        s.AppendLine("    fun callDom(vm: FletVirtualMachine, id: Int, arguments: List<Any?>): Any? {");
        foreach ((int start, int end, string type) in runs)
        {
            s.Append("        if (id < ").Append(FirstId + end).Append(") { return this.").Append(GroupName(type))
                .AppendLine("(vm, id, arguments); }");
        }
        s.AppendLine("        return this.unsupported(vm, id);");
        s.AppendLine("    }");

        foreach (string type in runs.Select(run => run.Type).Distinct())
        {
            s.AppendLine();
            s.Append("    fun ").Append(GroupName(type)).AppendLine("(vm: FletVirtualMachine, id: Int, arguments: List<Any?>): Any? {");
            s.AppendLine("        match (id) {");
            for (int index = 0; index < members.Count; index++)
            {
                DomMember member = members[index];
                if (member.Type != type || IsSynthesized(member))
                    continue;
                s.Append("            ").Append(FirstId + index).Append(" => {");
                List<string> body = Body(member);
                if (body.Count == 1)
                {
                    s.Append(' ').Append(body[0]).AppendLine(" }");
                }
                else
                {
                    s.AppendLine();
                    foreach (string line in body)
                        s.Append("                ").AppendLine(line);
                    s.AppendLine("            }");
                }
            }
            s.AppendLine("            _ => { return this.unsupported(vm, id); }");
            s.AppendLine("        }");
            s.AppendLine("    }");
        }
        s.AppendLine("}");
        return s.ToString().ReplaceLineEndings("\n");
    }

    private static bool IsSynthesized(DomMember member) =>
        member.Kind == DomMemberKind.Function && Synthesized.Contains(member.Name);

    private static string GroupName(string type) => type.Length == 0 ? "callGlobal" : "call" + type;

    private static bool HasReceiver(DomMember member) => member.Kind is not (DomMemberKind.Global or DomMemberKind.Function);

    /// <summary>The statements of one member's arm.</summary>
    private static List<string> Body(DomMember member)
    {
        string receiver = HasReceiver(member) ? $"(arguments[0] as {member.Type})" : "";
        int first = HasReceiver(member) ? 1 : 0;
        string Target(string name) => receiver.Length == 0 ? name : receiver + "." + name;

        switch (member.Kind)
        {
            case DomMemberKind.Global:
                return [$"return {member.Name};"];
            case DomMemberKind.Get:
                return [Returned(member.Return, Target(member.Name))];
            case DomMemberKind.Set:
                return [$"{Target(member.Name)} = {Argument(member, member.Parameters[0], first)};", "return null;"];
        }

        // A listener: the runner's wrapper, the same for the same page closure.
        if (member.Name == "addEventListener")
            return [$"{Target(member.Name)}(arguments[{first}] as String, this.eventListener(vm, arguments[{first + 1}]));", "return null;"];
        if (member.Name == "removeEventListener")
        {
            return
            [
                $"Any? removed = arguments[{first + 1}];",
                "if (removed is FletClosure closure) {",
                "    if (this.listenerSlots.containsKey(closure.serial)) {",
                "        Int slot = this.listenerSlots[closure.serial];",
                $"        {Target(member.Name)}(arguments[{first}] as String, this.listeners[slot] as Any);",
                "        this.listenerSlots.remove(closure.serial);",
                "        this.listeners[slot] = null;",
                "    }",
                "}",
                "return null;"
            ];
        }

        int required = member.RequiredParameters;
        int optional = member.Parameters.Length - required;
        if (optional == 0)
            return [Returned(member.Return, Call(member, Target(member.Name), first, member.Parameters.Length))];
        if (optional != 1)
            throw new InvalidOperationException($"{member.Type}.{member.Name}: more than one optional parameter.");
        return
        [
            $"if (arguments.length > {first + required}) {{",
            "    " + Returned(member.Return, Call(member, Target(member.Name), first, required + 1)),
            "}",
            Returned(member.Return, Call(member, Target(member.Name), first, required))
        ];
    }

    private static string Call(DomMember member, string target, int first, int count)
    {
        IEnumerable<string> arguments = member.Parameters.Take(count)
            .Select((parameter, k) => Argument(member, parameter, first + k));
        return $"{target}({string.Join(", ", arguments)})";
    }

    private static string Returned(string type, string expression) => type switch
    {
        "Void" => expression + "; return null;",
        "List<Element>" => $"return this.elements(vm, {expression});",
        _ => $"return {expression};"
    };

    /// <summary>One argument of the runner's call, from the page's value at <paramref name="index"/>.</summary>
    private static string Argument(DomMember member, DomParameter parameter, int index)
    {
        string value = $"arguments[{index}]";
        if (parameter.Type != "Any")
            return $"{value} as {parameter.Type}";
        return (member.Type, member.Name) switch
        {
            ("", "setTimeout" or "setInterval") => $"timerCallback(vm, {value})",
            ("", "onMessage") => $"messageListener(vm, {value})",
            // The console writes the value as the page's machine shows it (a list of the page's, a record).
            ("Console", _) => $"vm.toDisplayString({value})",
            // A node or a String: either is a value of the runner's own.
            (_, "append" or "prepend") => $"{value} as Any",
            _ => throw new InvalidOperationException(
                $"{member.Type}.{member.Name}'s parameter {parameter.Name} is Any: say how the runner passes it (PageDomModuleSource).")
        };
    }
}
