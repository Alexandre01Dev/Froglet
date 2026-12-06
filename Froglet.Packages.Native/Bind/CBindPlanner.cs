using System.Globalization;
using System.Text;

namespace Froglet.Packages.Native.Bind;

/// <summary>
/// Decides how each declaration of a C header crosses into Froglet (FROGLET_SPEC.md §14.6.2), applying the author's
/// rules first and frog bind's defaults otherwise, and records every default as a decision the author can see and
/// take over in bind.rules. What cannot cross is skipped with its reason, never dropped.
/// </summary>
public sealed class CBindPlanner(FrogBindSettings settings, FrogBindRules rules, CHeaderModel model)
{
    private readonly BindPlan _plan = new() { Settings = settings };
    private readonly Dictionary<CRecord, PlannedHandle> _handles = [];
    private readonly Dictionary<CRecord, PlannedRecord> _records = [];
    private readonly Dictionary<string, CFunction> _functions = model.Functions.ToDictionary(function => function.Name, StringComparer.Ordinal);
    private readonly string? _implementation = rules.OfKind("implementation").Select(rule => { rule.Used = true; return rule[0]; }).FirstOrDefault();

    /// <summary>The release functions <c>free</c> rules name: Froglet calls them itself, so their text parameter is only held.</summary>
    private readonly HashSet<string> _releases = rules.OfKind("free").Where(rule => rule.Arguments.Count == 2)
        .Select(rule => rule[1]).ToHashSet(StringComparer.Ordinal);

    public string ShimLibrary => _implementation is not null ? settings.Library : settings.Library + "_shim";

    public BindPlan Plan()
    {
        AddMacroFunctions();
        PlanHandles();
        PlanConstants();
        foreach (CFunction function in model.Functions.OrderBy(function => function.Name, StringComparer.Ordinal))
            PlanFunction(function);
        foreach (CRecord record in model.Records.Where(IsOwnRecord).OrderBy(record => record.Name, StringComparer.Ordinal))
        {
            if (!_records.ContainsKey(record) && !_handles.ContainsKey(record) && record.IsComplete && record.Name.Length > 0)
            {
                string? problem = RecordProblem(record);
                _plan.Skipped.Add(new CSkipped(record.Name, record.CSpelling,
                    problem is null ? "a struct no bound function takes or returns by value" : problem + " (a record holds scalars only)"));
            }
        }
        _plan.Skipped.AddRange(model.Skipped);
        _plan.EmptyMacros = model.EmptyMacros;
        _plan.Records.AddRange(_records.Values.OrderBy(record => record.Name, StringComparer.Ordinal));
        _plan.Handles.AddRange(_handles.Values.OrderBy(handle => handle.Name, StringComparer.Ordinal));
        if (_plan.Functions.Any(function => function.Shim is not null))
        {
            _plan.ShimLibrary = ShimLibrary;
            if (settings.IncludeDirectories.Count > 0)
            {
                _plan.Notes.Add($"shim/shim.c is built by frog install with the native line's -D definitions only: a header it " +
                                $"includes through '{settings.IncludeDirectories[0]}' must also be found from shim/ (vendor it next to the header)");
            }
            _plan.ShimPrologue = ShimPrologue();
        }
        ReportUnusedRules();
        _plan.FacadeBody = FacadeBody();
        return _plan;
    }

    private static bool IsOwnRecord(CRecord record) => record.IsOwn;

    // ───────────────────────────── handles ─────────────────────────────

    private void PlanHandles()
    {
        Dictionary<CRecord, BindRule> ruled = [];
        foreach (BindRule rule in rules.OfKind("handle"))
        {
            CRecord? record = model.Records.FirstOrDefault(candidate => candidate.Matches(rule[0]));
            if (record is null)
            {
                string? close = FrogBindRules.Closest(rule[0], model.Records.Select(candidate => candidate.Name).Where(name => name.Length > 0));
                rules.Report(rule, 0, $"'{rule[0]}' is not a struct of the headers" + (close is null ? "" : $"; did you mean '{close}'?"));
                continue;
            }
            if (!_functions.ContainsKey(rule[3]))
            {
                ReportUnknownFunction(rule, 3);
                continue;
            }
            rule.Used = true;
            ruled[record] = rule;
        }

        // Every opaque struct an own function takes or returns by pointer is a candidate.
        HashSet<CRecord> candidates = [.. ruled.Keys];
        foreach (CFunction function in model.Functions)
        {
            foreach (string spelling in function.Parameters.Select(parameter => parameter.TypeSpelling).Append(function.ResultSpelling))
            {
                CType type = model.Types.Resolve(spelling);
                if (type.Kind == CTypeKind.Pointer && type.Innermost is { Kind: CTypeKind.Record, Record: { IsComplete: false } record })
                    candidates.Add(record);
            }
        }

        foreach (CRecord record in candidates.OrderBy(record => record.Name, StringComparer.Ordinal))
        {
            string defaultName = BindNames.TypeName(record.Name, settings.Prefixes);
            if (ruled.TryGetValue(record, out BindRule? rule))
            {
                _handles[record] = new PlannedHandle(rule[1], record.CSpelling, rule[3]);
                continue;
            }
            List<string> closers = model.Functions
                .Where(function => function.Parameters.Count == 1 && BindNames.ReleaseWord(function.Name, record.Name) is not null &&
                                   model.Types.Resolve(function.Parameters[0].TypeSpelling) is { Kind: CTypeKind.Pointer, Pointee: { Kind: CTypeKind.Record } pointee } &&
                                   pointee.Record == record)
                .Select(function => function.Name)
                .Order(StringComparer.Ordinal)
                .ToList();
            if (closers.Count == 1)
            {
                _handles[record] = new PlannedHandle(defaultName, record.CSpelling, closers[0]);
                _plan.Decisions.Add($"handle {record.Name} {defaultName} close {closers[0]}  # default: the one function that takes a {record.Name} * and is named like a release");
            }
            else if (closers.Count == 0)
            {
                _plan.Decisions.Add($"handle {record.Name} {defaultName} close <function>  # not applied: no function named like a release takes a {record.Name} *, so it stays a Pointer");
            }
            else
            {
                _plan.Decisions.Add($"handle {record.Name} {defaultName} close {closers[0]}  # not applied: {closers.Count} candidates ({string.Join(", ", closers)}), so it stays a Pointer until a rule picks one");
            }
        }
    }

    private PlannedHandle? HandleOf(CType type) =>
        type is { Kind: CTypeKind.Record, Record: { } record } && _handles.TryGetValue(record, out PlannedHandle? handle) ? handle : null;

    // ───────────────────────────── constants ─────────────────────────────

    private void PlanConstants()
    {
        HashSet<string> skipped = SkipNames();
        HashSet<string> taken = new(StringComparer.Ordinal);
        List<PlannedConstant> constants = [];
        foreach (CEnum enumeration in model.Enums)
        {
            string origin = enumeration.Name.Length > 0 ? "enum " + enumeration.Name : enumeration.TypedefName ?? "anonymous enum";
            foreach ((string name, long value, bool unsigned) in enumeration.Constants)
            {
                if (skipped.Contains(name) || !taken.Add(name))
                    continue;
                // The reader marks a constant unsigned only when it is above Int64.MaxValue (it reads the rest as a long).
                if (unsigned)
                {
                    _plan.Skipped.Add(new CSkipped(name, $"{origin}: {name}", "a value above Int64.MaxValue, which a Froglet literal cannot write"));
                    continue;
                }
                string type = value is >= int.MinValue and <= int.MaxValue ? "Int32" : "Int64";
                string literal = value.ToString(CultureInfo.InvariantCulture);
                constants.Add(new PlannedConstant(name, type, literal, $"({name}) == {literal}LL", null));
            }
        }
        foreach (CConstant constant in model.Constants)
        {
            if (skipped.Contains(constant.Name) || !taken.Add(constant.Name))
                continue;
            if (!IsFrogletName(constant.Name))
            {
                _plan.Skipped.Add(new CSkipped(constant.Name, "#define " + constant.Name, "its name is a Froglet keyword"));
                continue;
            }
            string? check = constant.Type switch
            {
                "String" => $"sizeof({constant.Name}) == {constant.StringBytes + 1}",
                "Pointer" => null,
                _ => $"({constant.Name}) == {constant.CLiteral}"
            };
            string? comment = constant.Type == "Pointer" ? $"a sentinel address: {constant.Literal} cast to a pointer" : null;
            constants.Add(new PlannedConstant(constant.Name, constant.Type, constant.Literal, check, comment));
        }
        _plan.Constants.AddRange(constants.OrderBy(constant => constant.Name, StringComparer.Ordinal));
    }

    private static bool IsFrogletName(string name) => BindNames.Parameter(name, 0, new HashSet<string>()) == name;

    private HashSet<string> SkipNames()
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (BindRule rule in rules.OfKind("skip"))
            names.Add(rule[0]);
        return names;
    }

    // ───────────────────────────── functions ─────────────────────────────

    private void AddMacroFunctions()
    {
        foreach (BindRule rule in rules.OfKind("macro"))
        {
            System.Text.RegularExpressions.Match match = FrogBindRules.MacroRule().Match(rule.Rest);
            string name = match.Groups["name"].Value;
            List<(string Name, string Type)> parameters = [];
            foreach (string part in match.Groups["parameters"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = part.IndexOf(':');
                if (colon < 0)
                {
                    rules.Report(rule, 0, $"the parameter '{part}' of macro {name} needs a C type: name: type");
                    goto Next;
                }
                parameters.Add((part[..colon].Trim(), part[(colon + 1)..].Trim()));
            }
            {
                string result = match.Groups["result"].Value.Trim();
                rule.Used = true;
                CFunction function = new()
                {
                    Name = name,
                    TypeSpelling = $"{result} ({string.Join(", ", parameters.Select(parameter => parameter.Type))})",
                    ResultSpelling = result,
                    Parameters = parameters,
                    IsMacro = true,
                    NeedsWrapper = true
                };
                model.Functions.Add(function);
                _functions[name] = function;
            }
        Next:;
        }
    }

    private void PlanFunction(CFunction function)
    {
        if (rules.OfKind("skip").FirstOrDefault(rule => rule[0] == function.Name) is { } skipRule)
        {
            skipRule.Used = true;
            _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, "a skip rule"));
            return;
        }
        if (function.IsVariadic)
        {
            _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, "variadic (Froglet cannot pass '...' yet)"));
            return;
        }
        // A second release of a handle (sqlite3_close beside sqlite3_close_v2): calling it, then dispose(), would release
        // the pointer twice, so only the handle's own close function is bound.
        if (function.Parameters.Count == 1 && model.Types.Resolve(function.Parameters[0].TypeSpelling) is
                { Kind: CTypeKind.Pointer, Depth: 1, Pointee: { } released } &&
            HandleOf(released) is { } owner && owner.Close != function.Name &&
            BindNames.ReleaseWord(function.Name, released.Record!.Name) is not null)
        {
            _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration,
                $"it releases a {owner.Name}, which dispose() does with {owner.Close}: calling both would release it twice (a handle rule picks the release)"));
            return;
        }

        // A buffer whose count is not a size_t (char *buffer, uint32_t capacity): a list crosses with a size_t count, so a
        // shim wrapper takes the list and passes the library min(length, what its count type holds) — the caller can
        // no longer name more elements than the list has. The wrapper calls the library, so it is written only when the
        // shim is the library itself (an implementation rule): a separate shim library has nothing to link it to the
        // library with. Otherwise a void * stays the Pointer it was (no list to overrun), and a typed buffer is skipped
        // after the other checks — as a list beside its count, a caller could name more elements than it passed (a
        // param rule binds it as it is, at the author's word).
        HashSet<int> narrowCounts = NarrowCounts(function);
        string? narrowSkip = null;
        if (narrowCounts.Count > 0 && ShimLibrary != settings.Library)
        {
            narrowCounts.RemoveWhere(position => model.Types.Resolve(function.Parameters[position - 1].TypeSpelling).Pointee!.Kind == CTypeKind.Void);
            if (narrowCounts.Count > 0)
            {
                int position = narrowCounts.Min();
                (string countName, string countType) = function.Parameters[position];
                CType buffer = model.Types.Resolve(function.Parameters[position - 1].TypeSpelling).Pointee!;
                narrowSkip = $"its count '{countName}' is a {countType}, not a size_t: beside it, a list could be shorter than the count " +
                    $"says, and the shim that would clamp it cannot call {settings.Library} from another library " +
                    $"('param {function.Name} {ParameterRuleName(function.Parameters[position - 1].Name, position - 1)} ref List<{ElementOf(buffer)}>' " +
                    "binds it as it is, at your word)";
                narrowCounts.Clear();
            }
        }
        // A count in bytes after a buffer of wider elements (const float *v, size_t nbytes): a list crosses with its number of
        // elements, so joining them would tell the library the wrong length, and keeping them apart would let a caller
        // name more bytes than the list holds. The function is skipped after the other checks, with this reason first.
        if (ByteCountMismatch(function) is { } mismatch)
        {
            (string countName, _) = function.Parameters[mismatch + 1];
            CType buffer = model.Types.Resolve(function.Parameters[mismatch].TypeSpelling).Pointee!;
            narrowSkip = $"its count '{countName}' is in bytes, and a List<{ElementOf(buffer)}> crosses with its number of elements: " +
                $"the library would be told the wrong length ('param {function.Name} {ParameterRuleName(function.Parameters[mismatch].Name, mismatch)} " +
                $"ref List<{ElementOf(buffer)}>' binds it as it is, at your word)";
        }
        // A narrow count is left only when the shim is the library (an implementation rule), which wraps every function.
        bool wrapped = function.NeedsWrapper || _implementation is not null;
        string library = wrapped ? ShimLibrary : settings.Library;
        // A handle belongs to its own library's block: a separate shim library takes and returns Pointers.
        bool handlesAllowed = library == settings.Library;
        HashSet<string> names = new(StringComparer.Ordinal);
        List<string> parameters = [];
        List<string> decisions = [];
        List<(string CType, string CName, string? Call)> shimParameters = [];
        for (int index = 0; index < function.Parameters.Count; index++)
        {
            (string cName, string spelling) = function.Parameters[index];
            string name = BindNames.Parameter(cName, index, names);
            CType type = model.Types.Resolve(spelling);
            CType? next = index + 1 < function.Parameters.Count ? model.Types.Resolve(function.Parameters[index + 1].TypeSpelling) : null;
            shimParameters.Add((spelling, name, null));

            // An unnamed C parameter is named by the name frog bind gives it (argN, N from 1), as its decisions write it.
            string ruleName = ParameterRuleName(cName, index);
            BindRule? param = rules.OfKind("param").FirstOrDefault(rule => rule[0] == function.Name && rule[1] == ruleName);
            if (param is not null)
            {
                param.Used = true;
                string given = string.Join(' ', param.Arguments.Skip(2).Select(token => token.Text));
                bool byRef = given.StartsWith("ref ", StringComparison.Ordinal);
                string typeText = byRef ? given[4..].Trim() : given;
                parameters.Add($"{(byRef ? "ref " : "")}{name}: {typeText}");
                if (!byRef && typeText.StartsWith("List<", StringComparison.Ordinal) && next is not null)
                {
                    // A list crosses as a pointer and a size_t: a narrower count is clamped by the shim, and without
                    // one the call would pass a size_t where the library takes its own type.
                    bool narrow = next is { Kind: CTypeKind.Scalar, IsSize: false };
                    if (narrow && !wrapped)
                        rules.Report(param, 2, $"a list crosses as a pointer and a size_t, and {function.Name} takes a " +
                            $"{function.Parameters[index + 1].TypeSpelling} after {ruleName}: write ref {typeText} to keep its count apart");
                    index++;
                    string count = BindNames.Parameter(function.Parameters[index].Name, index, names);
                    shimParameters.Add(narrow
                        ? ("size_t", count, Clamped(function.Parameters[index].TypeSpelling, count, next.Scalar!))
                        : (function.Parameters[index].TypeSpelling, count, null));
                }
                continue;
            }

            string? problem = null;
            switch (type.Kind)
            {
                case CTypeKind.Scalar:
                    Note(type);
                    parameters.Add($"{name}: {type.Scalar}");
                    break;
                case CTypeKind.Record:
                    if (PlanRecord(type.Record!) is { } record)
                        parameters.Add($"{name}: {record.Name}");
                    else
                        problem = $"{type.Record!.CSpelling} by value: {RecordProblem(type.Record!)}";
                    break;
                case CTypeKind.Pointer:
                {
                    (string? text, string? why, bool consumesNext) = PointerParameter(function, ruleName, name, type, next,
                        index + 1 < function.Parameters.Count ? function.Parameters[index + 1].Name : null, narrowCounts.Contains(index + 1), handlesAllowed);
                    if (text is null)
                    {
                        problem = why;
                        break;
                    }
                    parameters.Add(text);
                    if (why is not null)
                        decisions.Add(why);
                    if (consumesNext)
                    {
                        Note(next!);
                        index++;
                        string count = BindNames.Parameter(function.Parameters[index].Name, index, names);
                        if (narrowCounts.Contains(index))
                        {
                            // The list's size_t count, clamped to what the C count can say: never more than the list holds.
                            shimParameters.Add(("size_t", count, Clamped(function.Parameters[index].TypeSpelling, count, next!.Scalar!)));
                        }
                        else
                        {
                            shimParameters.Add((function.Parameters[index].TypeSpelling, count, null));
                        }
                    }
                    break;
                }
                case CTypeKind.Function:
                    problem = $"a callback parameter ({spelling}): Froglet cannot pass a function to C yet";
                    break;
                default:
                    problem = $"the parameter type '{spelling}'" + (type.Reason is null ? "" : $": {type.Reason}");
                    break;
            }
            if (problem is not null)
            {
                _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, problem));
                return;
            }
        }
        if (narrowSkip is not null)
        {
            _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, narrowSkip));
            return;
        }

        CType result = model.Types.Resolve(function.ResultSpelling);
        string? resultText = null;
        string? free = null;
        string? comment = null;
        switch (result.Kind)
        {
            case CTypeKind.Void:
                break;
            case CTypeKind.Scalar:
                Note(result);
                resultText = result.Scalar;
                break;
            case CTypeKind.Record:
                if (PlanRecord(result.Record!) is { } record)
                {
                    resultText = record.Name;
                    break;
                }
                _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, $"returns {result.Record!.CSpelling} by value: {RecordProblem(result.Record!)}"));
                return;
            case CTypeKind.Pointer:
                (resultText, free, comment) = PointerResult(function, result, handlesAllowed);
                break;
            case CTypeKind.Function:
                _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, "returns a function pointer"));
                return;
            default:
                _plan.Skipped.Add(new CSkipped(function.Name, function.Declaration, $"the result type '{function.ResultSpelling}'" + (result.Reason is null ? "" : $": {result.Reason}")));
                return;
        }

        string froglet = function.Name;
        if (rules.OfKind("rename").FirstOrDefault(rule => rule[0] == function.Name) is { } rename)
        {
            rename.Used = true;
            froglet = rename[1];
        }
        string symbol = wrapped ? $"{settings.Library}_shim_{function.Name}" : function.Name;
        _plan.Decisions.AddRange(decisions);
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = froglet,
            Symbol = symbol,
            Parameters = parameters,
            Result = resultText,
            Free = free,
            Comment = comment,
            Library = library,
            CheckName = function.IsMacro ? null : function.Name,
            CheckType = function.IsMacro ? null : function.TypeSpelling,
            Shim = wrapped ? Wrapper(function, symbol, shimParameters) : null
        });
    }

    /// <summary>A pointer parameter's Froglet form, or null and the reason it cannot cross.</summary>
    private static readonly HashSet<string> CountWords = new(StringComparer.Ordinal)
    {
        "n", "num", "count", "cnt", "len", "length", "size", "sz", "capacity", "cap", "bytes", "nbytes", "nbyte", "items",
        "elements", "elems", "nelem", "nmemb", "total"
    };

    /// <summary>Whether a parameter is named like the count of the pointer before it: <c>size</c>, <c>out_length</c>, <c>nByte</c>.</summary>
    public static bool IsCountName(string name)
    {
        List<string> words = BindNames.Words(name).Select(word => word.ToLowerInvariant()).ToList();
        return words.Count > 0 && (CountWords.Contains(words[^1]) || words.Count > 1 && words[0] is "n" or "num" or "nb");
    }

    private static readonly HashSet<string> ByteWords = new(StringComparer.Ordinal) { "byte", "bytes", "nbyte", "nbytes" };

    /// <summary>Whether a count is named as a number of bytes: <c>nbytes</c>, <c>size_in_bytes</c>, <c>nByte</c>.</summary>
    public static bool IsByteCountName(string name) =>
        BindNames.Words(name).Any(word => ByteWords.Contains(word.ToLowerInvariant()));

    /// <summary>
    /// The position of a buffer of elements wider than a byte followed by an integer count named in bytes, with no param
    /// rule on the buffer, or null.
    /// </summary>
    private int? ByteCountMismatch(CFunction function)
    {
        for (int index = 0; index + 1 < function.Parameters.Count; index++)
        {
            CType buffer = model.Types.Resolve(function.Parameters[index].TypeSpelling);
            (string countName, string countSpelling) = function.Parameters[index + 1];
            CType count = model.Types.Resolve(countSpelling);
            if (buffer is { Kind: CTypeKind.Pointer, Depth: 1, Pointee: { Kind: CTypeKind.Scalar } pointee } &&
                pointee.Scalar is not ("Int8" or "UInt8") &&
                count is { Kind: CTypeKind.Scalar, IsEnum: false } && count.Scalar is not ("Bool" or "Float" or "Float32") &&
                IsByteCountName(countName) &&
                !rules.OfKind("param").Any(rule => rule[0] == function.Name && rule[1] == ParameterRuleName(function.Parameters[index].Name, index)))
                return index;
        }
        return null;
    }

    /// <summary>
    /// The positions of the counts that follow a buffer and are not a size_t (an int, a uint32_t): a mutable or array
    /// pointer of scalars, or a void *, then an integer named like a count, with no param rule on the buffer.
    /// </summary>
    private HashSet<int> NarrowCounts(CFunction function)
    {
        HashSet<int> positions = [];
        for (int index = 0; index + 1 < function.Parameters.Count; index++)
        {
            CType buffer = model.Types.Resolve(function.Parameters[index].TypeSpelling);
            (string countName, string countSpelling) = function.Parameters[index + 1];
            CType count = model.Types.Resolve(countSpelling);
            if (buffer is not { Kind: CTypeKind.Pointer, Depth: 1, Pointee: { } pointee } ||
                pointee.Kind is not (CTypeKind.Scalar or CTypeKind.Void) ||
                pointee is { IsPlainChar: true, IsConst: true } ||
                count is not { Kind: CTypeKind.Scalar, IsEnum: false } || count.Scalar is "Bool" or "Float" or "Float32" ||
                count.IsSize || !IsCountName(countName) ||
                rules.OfKind("param").Any(rule => rule[0] == function.Name && rule[1] == ParameterRuleName(function.Parameters[index].Name, index)))
                continue;
            positions.Add(index + 1);
            index++;
        }
        return positions;
    }

    /// <summary>A list's size_t <paramref name="count"/> as the C count type, never above what that type holds.</summary>
    private static string Clamped(string countType, string count, string scalar)
    {
        string limit = CountLimit(scalar);
        return $"({countType})({count} > (size_t){limit} ? (size_t){limit} : {count})";
    }

    /// <summary>The C limit of a count of <paramref name="scalar"/> type, from stdint.h or limits.h.</summary>
    private static string CountLimit(string scalar) => scalar switch
    {
        "Int8" => "INT8_MAX",
        "UInt8" => "UINT8_MAX",
        "Int16" => "INT16_MAX",
        "UInt16" => "UINT16_MAX",
        "Int32" => "INT32_MAX",
        "UInt32" => "UINT32_MAX",
        "UInt64" => "UINT64_MAX",
        "CLong" => "LONG_MAX",
        "CULong" => "ULONG_MAX",
        _ => "INT64_MAX"
    };

    /// <summary>How a <c>param</c> rule names a parameter: its C name, or <c>argN</c> (N from 1) when the header gives none.</summary>
    private static string ParameterRuleName(string cName, int index) => cName.Length > 0 ? cName : $"arg{index + 1}";

    private (string? Text, string? Why, bool ConsumesNext) PointerParameter(CFunction function, string ruleName, string name, CType type,
        CType? next, string? nextName, bool narrowCount, bool handlesAllowed)
    {
        CType pointee = type.Pointee!;
        // A size_t after a pointer is its count only when named like one (or unnamed): lfjs_new(void *user, size_t
        // memory_limit) passes a pointer and a limit, not a buffer.
        bool countFollows = next is { Kind: CTypeKind.Scalar, IsSize: true } && (nextName is null or "" || IsCountName(nextName));
        if (narrowCount)
        {
            string element = pointee.Kind == CTypeKind.Void || pointee.IsCharacter ? "UInt8" : ElementOf(pointee);
            if (pointee.Kind == CTypeKind.Scalar)
                Note(pointee);
            return ($"{name}: List<{element}>", $"param {function.Name} {ruleName} List<{element}>  # default: a {type.Spelling} and its " +
                $"{next!.Spelling} count '{nextName}' are one list; the shim passes min(length, {CountLimit(next.Scalar!)})", true);
        }
        string paramRule = $"param {function.Name} {ruleName}";
        if (pointee.Kind == CTypeKind.Function)
            return (null, $"a callback parameter ({type.Spelling}): Froglet cannot pass a function to C yet", false);
        if (type.Innermost is { Kind: CTypeKind.Unsupported, Reason: "a va_list" })
            return (null, "a va_list parameter (variadic: Froglet cannot pass '...' yet)", false);
        if (type.Depth >= 2)
        {
            CType inner = pointee.Pointee!;
            if (pointee.Kind == CTypeKind.Pointer && HandleOf(inner) is { } handle && handlesAllowed)
                return ($"ref {name}: {handle.Name}", null, false);
            if (pointee.Pointee!.Kind == CTypeKind.Function)
                return (null, $"a pointer to a callback ({type.Spelling})", false);
            return ($"ref {name}: Pointer?", $"{paramRule} ref Pointer?  # default: a {type.Spelling} is an out-pointer the library fills", false);
        }
        switch (pointee.Kind)
        {
            case CTypeKind.Scalar when countFollows:
            {
                string element = ElementOf(pointee);
                Note(pointee);
                return ($"{name}: List<{element}>", $"{paramRule} List<{element}>  # default: a {type.Spelling} followed by its size_t count is one list", true);
            }
            case CTypeKind.Void when countFollows:
                return ($"{name}: List<UInt8>", $"{paramRule} List<UInt8>  # default: a {type.Spelling} followed by its size_t count is one byte list", true);
            case CTypeKind.Scalar when pointee.IsPlainChar && pointee.IsConst:
                return ($"{name}: String?", null, false);
            case CTypeKind.Scalar when pointee.IsCharacter && _releases.Contains(function.Name):
                return ($"{name}: Pointer?", $"{paramRule} Pointer?  # default: {function.Name} is the release a free rule names; Froglet calls it on the text itself", false);
            case CTypeKind.Scalar when pointee.IsCharacter:
                return ($"ref {name}: List<UInt8>", $"{paramRule} ref List<UInt8>  # default: a {type.Spelling} is a byte buffer whose size is given elsewhere", false);
            case CTypeKind.Scalar when pointee.IsConst:
            {
                Note(pointee);
                string element = ElementOf(pointee);
                return ($"ref {name}: List<{element}>", $"{paramRule} ref List<{element}>  # default: a {type.Spelling} is an array whose count is given elsewhere", false);
            }
            case CTypeKind.Scalar:
                Note(pointee);
                return ($"ref {name}: {pointee.Scalar}", $"{paramRule} ref {pointee.Scalar}  # default: a {type.Spelling} is an out-parameter", false);
            case CTypeKind.Void:
                return ($"{name}: Pointer?", null, false);
            case CTypeKind.Record when HandleOf(pointee) is { } handle && handlesAllowed:
                return ($"{name}: {handle.Name}", null, false);
            case CTypeKind.Record when !pointee.Record!.IsComplete || _handles.ContainsKey(pointee.Record):
                return ($"{name}: Pointer?", null, false);
            case CTypeKind.Record:
                return (null, $"{pointee.Record!.CSpelling} passed by pointer: Froglet passes structs by value only (a handle rule makes it opaque)", false);
            default:
                return ($"{name}: Pointer?", $"{paramRule} Pointer?  # default: a pointer to '{pointee.Spelling}', which Froglet only holds", false);
        }
    }

    private static string ElementOf(CType scalar) => scalar.IsPlainChar ? "UInt8" : scalar.Scalar!;

    private (string Result, string? Free, string? Comment) PointerResult(CFunction function, CType type, bool handlesAllowed)
    {
        CType pointee = type.Pointee!;
        BindRule? freeRule = rules.OfKind("free").FirstOrDefault(rule => rule[0] == function.Name);
        BindRule? borrowed = rules.OfKind("borrowed").FirstOrDefault(rule => rule[0] == function.Name);
        BindRule? owned = rules.OfKind("owned").FirstOrDefault(rule => rule[0] == function.Name);
        // A char * result is text; so is a const unsigned char * (SQLite's column text, libxml2's xmlChar), while a
        // mutable unsigned char * is a byte buffer (stb_image's pixels), which stays a Pointer.
        if (type.Depth == 1 && pointee is { Kind: CTypeKind.Scalar, IsCharacter: true } && (pointee.IsPlainChar || pointee.IsConst))
        {
            if (freeRule is not null)
            {
                freeRule.Used = true;
                if (!_functions.ContainsKey(freeRule[1]))
                    ReportUnknownFunction(freeRule, 1);
                return ("String?", freeRule[1], null);
            }
            if (borrowed is not null)
            {
                borrowed.Used = true;
                return ("String?", null, null);
            }
            if (!pointee.IsConst)
            {
                _plan.Decisions.Add($"free {function.Name} <release function>  # not applied: a char * result is copied and left to the library unless a rule names its release");
                return ("String?", null, "borrowed? a char * result: if the caller owns it, add a free rule");
            }
            return ("String?", null, null);
        }
        if (freeRule is not null)
        {
            freeRule.Used = true;
            rules.Report(freeRule, 0, $"{function.Name} does not return a string ({function.ResultSpelling}): 'free' applies to char * results");
        }
        if (type.Depth == 1 && HandleOf(pointee) is { } handle && handlesAllowed)
        {
            string? word = BindNames.OwnerWord(function.Name);
            if (owned is not null || borrowed is null && word is not null)
            {
                if (owned is not null)
                    owned.Used = true;
                else
                    _plan.Decisions.Add($"owned {function.Name}  # default: named like an owner ('{word}'), so its {pointee.Spelling} is a new {handle.Name}");
                return (handle.Name + "?", null, null);
            }
            if (borrowed is not null)
            {
                borrowed.Used = true;
                return ("Pointer?", null, $"borrowed: a {handle.Name} the library keeps");
            }
            _plan.Decisions.Add($"borrowed {function.Name}  # default: not named like an owner, so its {type.Spelling} stays a Pointer (a handle would release it)");
            return ("Pointer?", null, $"borrowed? a {handle.Name} pointer: an owned rule makes it a new {handle.Name}");
        }
        if (owned is not null)
        {
            owned.Used = true;
            rules.Report(owned, 0, $"{function.Name} does not return a handle ({function.ResultSpelling}): 'owned' applies to results of a handle's type");
        }
        if (borrowed is not null)
            borrowed.Used = true;
        return ("Pointer?", null, pointee.Kind == CTypeKind.Void || borrowed is not null ? null : "borrowed?");
    }

    private void Note(CType scalar)
    {
        if (scalar.Kind == CTypeKind.Scalar && scalar.ScalarSpelling is { } spelling)
        {
            _plan.ScalarSpellings[spelling] = scalar.Scalar!;
            if (scalar.IsEnum)
                _plan.Enumerations.Add(spelling);
        }
    }

    // ───────────────────────────── records ─────────────────────────────

    private PlannedRecord? PlanRecord(CRecord record)
    {
        if (_records.TryGetValue(record, out PlannedRecord? planned))
            return planned;
        if (RecordProblem(record) is not null)
            return null;
        HashSet<string> names = new(StringComparer.Ordinal);
        List<(string, string, string)> fields = [];
        foreach ((string name, CType type) in record.Fields)
        {
            Note(type);
            if (type.IsEnum)
                _plan.Enumerations.Add(record.CSpelling + "." + name);
            fields.Add((BindNames.Parameter(name, fields.Count, names), name, type.Scalar!));
        }
        planned = new PlannedRecord(BindNames.TypeName(record.Name, settings.Prefixes), record.CSpelling, fields);
        _records[record] = planned;
        return planned;
    }

    private static string? RecordProblem(CRecord record)
    {
        if (!record.IsComplete)
            return "it is opaque";
        if (record.IsUnion)
            return "a union";
        if (record.HasBitFields)
            return "it has bit-fields";
        if (record.Fields.Count == 0)
            return "it has no fields";
        // An anonymous member first: clang spells its type with the header's path, which a committed file must not hold.
        if (record.Fields.Any(field => field.Name.Length == 0))
            return "it has an anonymous member";
        foreach ((string name, CType type) in record.Fields)
        {
            if (type.Kind != CTypeKind.Scalar)
                return $"its field '{name}' is of type '{type.Spelling}', not a number or a bool";
        }
        return null;
    }

    // ───────────────────────────── shim ─────────────────────────────

    private string Wrapper(CFunction function, string symbol, List<(string CType, string CName, string? Call)> parameters)
    {
        string result = function.ResultSpelling;
        StringBuilder text = new();
        text.Append("FROGLET_SHIM_EXPORT ").Append(Declarator(result, symbol, parameters.Count == 0 ? "void"
            : string.Join(", ", parameters.Select(parameter => Declarator(parameter.CType, parameter.CName, null))))).Append(" {\n    ");
        if (result.Trim() != "void")
            text.Append("return ");
        text.Append(function.Name).Append('(').Append(string.Join(", ", parameters.Select(parameter => parameter.Call ?? parameter.CName))).Append(");\n}\n");
        return text.ToString();
    }

    /// <summary>A C declarator: <paramref name="name"/> of <paramref name="type"/>, a function when <paramref name="parameters"/> is given.</summary>
    private static string Declarator(string type, string name, string? parameters)
    {
        string suffix = parameters is null ? "" : $"({parameters})";
        if (type.Contains("(*)", StringComparison.Ordinal))
            return type.Replace("(*)", $"(*{name}{suffix})", StringComparison.Ordinal);
        if (type.EndsWith(']'))
        {
            int bracket = type.IndexOf('[');
            return $"{type[..bracket].TrimEnd()} {name}{suffix}{type[bracket..]}";
        }
        return type.EndsWith('*') ? $"{type}{name}{suffix}" : $"{type} {name}{suffix}";
    }

    private string ShimPrologue()
    {
        StringBuilder text = new();
        // A list's count is clamped to the C count's limit (NarrowCounts).
        bool narrow = _plan.Functions.Any(function => function.Shim?.Contains("(size_t)", StringComparison.Ordinal) == true);
        text.Append("/* The functions the headers declare that a library cannot export as they are — ")
            .Append(_implementation is not null ? $"a header-only library, compiled here with {_implementation}" : "static inline functions and macros")
            .Append(" — each wrapped in a real exported function. Generated by frog bind; do not edit. */\n");
        text.Append("#if defined(_WIN32)\n#  define FROGLET_SHIM_EXPORT __declspec(dllexport)\n#else\n#  define FROGLET_SHIM_EXPORT __attribute__((visibility(\"default\")))\n#endif\n\n");
        if (narrow)
            text.Append("#include <limits.h>\n#include <stddef.h>\n#include <stdint.h>\n\n");
        if (_implementation is not null)
            text.Append("/* The whole library is compiled here, with its own warnings silenced: they are its author's. */\n#define ").Append(_implementation).Append('\n');
        text.Append("@INCLUDES@");
        return text.ToString();
    }

    // ───────────────────────────── rules ─────────────────────────────

    private void ReportUnknownFunction(BindRule rule, int argument)
    {
        string name = rule[argument];
        string? close = FrogBindRules.Closest(name, _functions.Keys);
        rules.Report(rule, argument, $"'{name}' is not a function of the headers" + (close is null ? "" : $"; did you mean '{close}'?"));
    }

    private void ReportUnusedRules()
    {
        HashSet<string> declared = new(_functions.Keys, StringComparer.Ordinal);
        declared.UnionWith(_plan.Constants.Select(constant => constant.Name));
        declared.UnionWith(model.Constants.Select(constant => constant.Name));
        declared.UnionWith(model.Skipped.Select(skipped => skipped.Name));
        declared.UnionWith(model.Enums.SelectMany(enumeration => enumeration.Constants.Select(constant => constant.Name)));
        declared.UnionWith(model.Records.Select(record => record.Name));
        foreach (BindRule rule in rules.Rules.Where(rule => !rule.Used && rule.Kind is "skip" or "rename" or "free" or "borrowed" or "owned" or "param"))
        {
            if (rule.Kind == "skip" && declared.Contains(rule[0]))
                continue;
            if (!_functions.ContainsKey(rule[0]))
            {
                string? close = FrogBindRules.Closest(rule[0], declared);
                rules.Report(rule, 0, $"'{rule[0]}' is not declared by the headers" + (close is null ? "" : $"; did you mean '{close}'?"));
            }
            else if (_plan.Skipped.Any(skipped => skipped.Name == rule[0]))
            {
                rules.Report(rule, 0, $"{rule[0]} is skipped ({_plan.Skipped.First(skipped => skipped.Name == rule[0]).Reason}), so this rule changes nothing");
            }
            else if (rule.Kind == "param")
            {
                string? close = FrogBindRules.Closest(rule[1], _functions[rule[0]].Parameters.Select((parameter, index) => ParameterRuleName(parameter.Name, index)));
                rules.Report(rule, 1, $"{rule[0]} has no parameter '{rule[1]}'" + (close is null ? "" : $"; did you mean '{close}'?"));
            }
            else if (rule.Kind is "free" or "owned" or "borrowed")
            {
                string applies = rule.Kind switch
                {
                    "free" => "char * results",
                    "owned" => "results of a handle's type",
                    _ => "char * results and results of a handle's type",
                };
                rules.Report(rule, 0, $"{rule[0]} returns {_functions[rule[0]].ResultSpelling}: '{rule.Kind}' applies to {applies}");
            }
        }
        foreach (BindRule rule in rules.Rules.Where(rule => rule.Kind is "instantiate" or "overload"))
            rules.Report(rule.Line, rule.Column, $"'{rule.Kind}' applies to C++ bindings; this one is C");
    }

    private string FacadeBody()
    {
        StringBuilder text = new();
        text.Append("// Wrap the raw API here: return Result<T, String> where the library returns error codes, keep each\n")
            .Append("// handle inside a class that is Disposable so callers can write `using`, and export only what users need.\n");
        PlannedHandle? handle = _plan.Handles.FirstOrDefault();
        PlannedFunction? opener = handle is null ? null : _plan.Functions.FirstOrDefault(function =>
            function.Parameters.Any(parameter => parameter.StartsWith("ref ", StringComparison.Ordinal) && parameter.EndsWith(": " + handle.Name, StringComparison.Ordinal)) ||
            function.Result == handle.Name + "?");
        if (handle is not null)
        {
            text.Append("//\n// For example, a class that owns a ").Append(handle.Name).Append(" (released by ").Append(handle.Close).Append("):\n//\n")
                .Append("// export class ").Append(handle.Name).Append("Owner : Disposable {\n")
                .Append("//     var raw: ").Append(handle.Name).Append(";\n")
                .Append("//     init(raw: ").Append(handle.Name).Append(") { this.raw = raw; }\n")
                .Append("//     fun dispose() { this.raw.dispose(); }\n// }\n");
            if (opener is not null)
                text.Append("//\n// ").Append(opener.FrogletName).Append(" gives one: see its declaration in the raw file.\n");
        }
        return text.ToString();
    }
}
