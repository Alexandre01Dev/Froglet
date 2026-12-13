using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Iterator chains (FROGLET_SPEC.md §8.1, Docs/froglet/iterators.md): <c>xs.filter(p).map(f).sum()</c> on a collection
/// a <c>for</c> can iterate, or on a call to the standard <c>range</c>. A chain is a compile-time form: it is fused here
/// into the bytecode of the one loop a person would write, inline lambdas compiled in place, so every backend that
/// compiles a <c>for</c> compiles a chain, and no iterator, closure or intermediate collection exists at run time.
/// </summary>
internal sealed partial class BytecodeCompiler
{
    private static readonly HashSet<string> s_chainAdapters = new(StringComparer.Ordinal)
    {
        "map", "filter", "take", "skip", "takeWhile", "skipWhile", "enumerate", "zip", "flatMap"
    };

    private static readonly HashSet<string> s_chainTerminals = new(StringComparer.Ordinal)
    {
        "collect", "toList", "toSet", "sum", "count", "min", "max", "fold", "reduce", "any", "all", "find", "forEach",
        "retain", "replaceAll"
    };

    /// <summary>The adapters after which a step's value is still the source List's element at the step's index.</summary>
    private static readonly HashSet<string> s_chainIdentityAdapters = new(StringComparer.Ordinal)
    {
        "filter", "take", "skip", "takeWhile", "skipWhile"
    };

    /// <summary>One <c>.name(arguments)</c> of a chain.</summary>
    private sealed record ChainLink(string Name, CallExpressionSyntax Call, MemberAccessExpressionSyntax Member);

    /// <summary>A chain as written: its source, its adapters in order, its terminal when it has one.</summary>
    private sealed class IteratorChain(
        ExpressionSyntax source,
        CallExpressionSyntax? range,
        string sourceType,
        string[] itemTypes,
        List<ChainLink> adapters,
        ChainLink? terminal,
        CallExpressionSyntax outer)
    {
        public ExpressionSyntax Source { get; } = source;

        /// <summary>The <c>range(start, end[, step])</c> call iterated as a counter, or null.</summary>
        public CallExpressionSyntax? Range { get; } = range;

        public string SourceType { get; } = sourceType;

        /// <summary>The types of the one or two values the source yields per step.</summary>
        public string[] ItemTypes { get; } = itemTypes;

        public List<ChainLink> Adapters { get; } = adapters;

        public ChainLink? Terminal { get; } = terminal;

        public CallExpressionSyntax Outer { get; } = outer;
    }

    /// <summary>How one function argument of a chain is applied to a step.</summary>
    private sealed class ChainFunction(ExpressionSyntax argument, AnonymousFunctionExpressionSyntax? inline,
        ExpressionSyntax? inlineBody, IReadOnlyList<StatementSyntax>? prefix = null)
    {
        public ExpressionSyntax Argument { get; } = argument;

        /// <summary>The statements of an inline block body before the value it ends with, compiled in place too.</summary>
        public IReadOnlyList<StatementSyntax> Prefix { get; } = prefix ?? [];

        /// <summary>Whether the inline lambda's one parameter is <c>ref</c>: it aliases the source List's element.</summary>
        public bool IsReference => Inline is { Parameters: [{ IsReference: true }] };

        /// <summary>The lambda compiled in place, or null when the argument is a function value called per step.</summary>
        public AnonymousFunctionExpressionSyntax? Inline { get; } = inline;

        public ExpressionSyntax? InlineBody { get; } = inlineBody;

        /// <summary>The local holding the evaluated function value, when it is not inline.</summary>
        public VariableSymbol? Value { get; set; }
    }

    /// <summary>The checker's view of one stage: what flows in, what flows out.</summary>
    private sealed class ChainStage(ChainLink link, string[] input)
    {
        public ChainLink Link { get; } = link;

        public string[] Input { get; } = input;

        public string[] Output { get; set; } = input;

        public ChainFunction? Function { get; set; }

        /// <summary>For flatMap and zip: the element type of the inner or other collection.</summary>
        public string InnerType { get; set; } = FletTypeFacts.Any;

        public CallExpressionSyntax? InnerRange { get; set; }

        // Locals, filled when the stage is emitted.
        public VariableSymbol? Count { get; set; }
        public VariableSymbol? Limit { get; set; }
        public VariableSymbol? Flag { get; set; }
        public VariableSymbol? Other { get; set; }
        public VariableSymbol? OtherVersion { get; set; }
        public VariableSymbol? OtherIndex { get; set; }
        public VariableSymbol? OtherEnd { get; set; }
        public VariableSymbol? OtherStep { get; set; }
    }

    private sealed class ChainPlan(IteratorChain chain, List<ChainStage> stages, ChainStage? terminal, string resultType)
    {
        public IteratorChain Chain { get; } = chain;

        public List<ChainStage> Stages { get; } = stages;

        public ChainStage? Terminal { get; } = terminal;

        public string ResultType { get; } = resultType;

        /// <summary>The collected type of a chain without a terminal, or of collect/toList/toSet.</summary>
        public string CollectionType { get; init; } = FletTypeFacts.Any;

        /// <summary>The source collection and the step's index, set while the loop is emitted.</summary>
        public VariableSymbol? Source { get; set; }

        public VariableSymbol? Index { get; set; }

        public VariableSymbol? Version { get; set; }

        /// <summary>The eight lanes of a Float sum, empty for any other terminal (see <see cref="FloatSumLanes"/>).</summary>
        public VariableSymbol[] Lanes { get; set; } = [];

        /// <summary>
        /// While a block of eight steps is emitted, the lane this step adds to (see <see cref="CanUnrollFloatSum"/>);
        /// -1 in the loop that rotates the lanes.
        /// </summary>
        public int BlockLane { get; set; } = -1;
    }

    /// <summary>
    /// A Float <c>sum()</c> adds in eight lanes: the k-th value goes to lane k mod 8, each lane adds its values in
    /// order, and the lanes meet as ((0 + 4) + (2 + 6)) + ((1 + 5) + (3 + 7)). The order is fixed by the language, so
    /// every backend and every processor gives the same Float; it is the order of two 4-wide vector accumulators, so
    /// native code can add eight values at a time instead of waiting on each addition in turn. The lanes rotate: the
    /// value is added to the front lane, which then moves to the back. The meeting order gives the same Float whatever
    /// the rotation, since it only pairs lane k with lane k + 4 and Float addition is commutative.
    /// </summary>
    private const int FloatSumLanes = 8;

    /// <summary>Syntax nodes an inline lambda may have for its Float sum chain to be compiled in blocks of eight.</summary>
    private const int MaxUnrolledLambdaNodes = 120;

    /// <summary>How many chains being compiled in blocks of eight enclose the code being compiled.</summary>
    private int _unrolledChainDepth;

    /// <summary>
    /// Whether a Float <c>sum()</c> chain is compiled in blocks of eight steps before the rotating loop takes the last
    /// few: step k of a block adds to lane k, so no lane moves, and every lane still adds its values in order. The
    /// virtual machine then does one addition per value instead of nine moves, and the C backend sees a counted loop
    /// stepping by eight (CFunctionEmitter.Versioning.cs) whose additions clang turns into two vector accumulators.
    /// </summary>
    /// <remarks>
    /// Only a List-like source, and stages that pass each value on: a filter or a skip would change which lane a value
    /// reaches. take, takeWhile and zip may end the chain inside a block, which leaves the lanes where the rotating
    /// loop would have. An inline lambda is compiled once per step of the block and once for the rotating loop, so a
    /// large one, one holding a nested function, or a chain already inside an unrolled block stays rolled.
    /// </remarks>
    private bool CanUnrollFloatSum(ChainPlan plan)
    {
        if (plan.Lanes.Length != FloatSumLanes || plan.Chain.Range is not null || plan.Chain.ItemTypes.Length != 1 ||
            _unrolledChainDepth > 0)
            return false;
        foreach (ChainStage stage in plan.Stages)
        {
            if (stage.Link.Name is not ("map" or "enumerate" or "zip" or "take" or "takeWhile"))
                return false;
            if (stage.Function?.Inline is { } lambda)
            {
                SyntaxNode body = (SyntaxNode?)lambda.ExpressionBody ?? lambda.Body!;
                int nodes = 0;
                foreach (SyntaxNode node in body.DescendantsAndSelf())
                {
                    if (node is AnonymousFunctionExpressionSyntax || ++nodes > MaxUnrolledLambdaNodes)
                        return false;
                }
            }
        }
        return true;
    }

    /// <summary>
    /// Blocks of eight steps of a Float sum chain, while at least eight items are left: one test of the count, then
    /// eight steps reading <c>source[index + k]</c>, each adding to lane k. The rotating loop that follows takes what
    /// is left, from lane 0, since the lanes are back in place after each block.
    /// </summary>
    private void EmitFloatSumBlocks(ChainPlan plan, VariableSymbol collection, VariableSymbol index,
        VariableSymbol version, List<int> exitPatches, VariableSymbol? accumulator)
    {
        IteratorChain chain = plan.Chain;
        TextSpan span = chain.Outer.Span;
        TextSpan sourceSpan = chain.Source.Span;
        // index < count - 7: count is never negative, so the subtraction cannot overflow, and index + 7 < count.
        int header = _instructions.Count;
        EmitLoad(index, span);
        EmitLoad(collection, span);
        EmitLoad(version, span);
        Emit(OpCode.GetIterationCount, sourceSpan);
        EmitInt(FloatSumLanes - 1, span);
        Emit(OpCode.Subtract, span);
        Emit(OpCode.Less, span);
        int done = EmitJump(OpCode.JumpIfFalse, span);
        ChainLoop block = new();
        _unrolledChainDepth++;
        for (int lane = 0; lane < FloatSumLanes; lane++)
        {
            EmitTakeChecks(plan, fromStage: 0, exitPatches);
            VariableSymbol item = AllocateTemporary("chain-item", chain.ItemTypes[0]);
            EmitLoad(collection, sourceSpan);
            EmitLoad(index, sourceSpan);
            if (lane > 0)
            {
                EmitInt(lane, sourceSpan);
                Emit(OpCode.Add, sourceSpan);
            }
            EmitLoad(version, sourceSpan);
            Emit(OpCode.GetIterationItem, sourceSpan);
            EmitCopyIfStruct(chain.ItemTypes[0], sourceSpan);
            ReserveFreshLoopCell(item, sourceSpan, includeGlobal: true);
            EmitStore(item, sourceSpan);
            plan.BlockLane = lane;
            EmitChainStages(plan, 0, [item], block, exitPatches, accumulator, has: null);
        }
        plan.BlockLane = -1;
        _unrolledChainDepth--;
        // No stage that unrolls skips a step, so nothing jumps to the next one.
        System.Diagnostics.Debug.Assert(block.NextPatches.Count == 0);
        EmitLoad(index, span);
        EmitInt(FloatSumLanes, span);
        Emit(OpCode.Add, span);
        EmitStore(index, span);
        Emit(OpCode.Jump, header, span);
        PatchJump(done, _instructions.Count);
    }

    // ───────────── Recognition ─────────────

    /// <summary>
    /// Reads <paramref name="call"/> as an iterator chain: a run of chain members whose innermost receiver is a
    /// collection a <c>for</c> iterates, or a call to the standard <c>range</c>. Anything else is an ordinary call.
    /// </summary>
    private bool TryGetIteratorChain(CallExpressionSyntax call, out IteratorChain? chain)
    {
        chain = null;
        if (call.Target is not MemberAccessExpressionSyntax { IsSafe: false } outerMember)
            return false;
        string outerName = outerMember.NameToken.Text;
        if (!s_chainAdapters.Contains(outerName) && !s_chainTerminals.Contains(outerName))
            return false;
        // `v.count()` on an included constant module names its constant `count` (FLET1285 when called), not a chain.
        if (IsConstantModuleMember(outerMember))
            return false;

        // Every link from the outermost in; the innermost receiver that is a source starts the chain, so a class's own
        // map (or anything else that is not a collection) stays an ordinary call and may itself be a chain's source.
        List<ChainLink> links = [new ChainLink(outerName, call, outerMember)];
        ExpressionSyntax receiver = outerMember.Receiver;
        while (receiver is CallExpressionSyntax { Target: MemberAccessExpressionSyntax { IsSafe: false } member } inner &&
               s_chainAdapters.Contains(member.NameToken.Text) && !IsConstantModuleMember(member))
        {
            links.Add(new ChainLink(member.NameToken.Text, inner, member));
            receiver = member.Receiver;
        }
        for (int innermost = links.Count - 1; innermost >= 0; innermost--)
        {
            ExpressionSyntax source = links[innermost].Member.Receiver;
            if (!IsIteratorSource(source, out CallExpressionSyntax? range, out string sourceType, out string[] items))
                continue;
            List<ChainLink> adapters = links.Take(innermost + 1).Reverse().ToList();
            ChainLink? terminal = null;
            if (s_chainTerminals.Contains(outerName))
            {
                terminal = adapters[^1];
                adapters.RemoveAt(adapters.Count - 1);
            }
            chain = new IteratorChain(source, range, sourceType, items, adapters, terminal, call);
            return true;
        }
        return false;
    }

    /// <summary>
    /// A chain's source: a List, ReadList, Map or any other collection <c>for</c> iterates (Map and the keyed
    /// collections yield their key and value), or <c>range(start, end[, step])</c> resolved to the standard one.
    /// </summary>
    private bool IsIteratorSource(ExpressionSyntax source, out CallExpressionSyntax? range, out string sourceType,
        out string[] items)
    {
        range = null;
        items = [];
        if (IsStandardRangeCall(source))
        {
            range = (CallExpressionSyntax)source;
            sourceType = FletTypeFacts.MakeListType(FletTypeFacts.Int);
            items = [FletTypeFacts.Int];
            return true;
        }

        sourceType = InferExpressionType(source);
        if (FletTypeFacts.IsNullableType(sourceType))
            return false;
        string runtime = FletTypeFacts.GetRuntimeTypeName(sourceType);
        if (runtime == FletTypeFacts.Any)
            return false;
        if (FletTypeFacts.TryGetMapTypes(sourceType, out string key, out string value) ||
            FletTypeFacts.TryGetKeyedCollectionType(sourceType, out _, out key, out value))
        {
            items = [key, value];
            return true;
        }
        if (runtime == FletTypeFacts.Map)
        {
            items = [FletTypeFacts.Any, FletTypeFacts.Any];
            return true;
        }
        if (FletTypeFacts.TryGetListElementType(sourceType, out string element))
        {
            items = [element];
            return true;
        }
        if (runtime == FletTypeFacts.List)
        {
            items = [FletTypeFacts.Any];
            return true;
        }
        if (IsIterableElementCollection(sourceType, out string item))
        {
            items = [item];
            return true;
        }
        return false;
    }

    private bool IsStandardRangeCall(ExpressionSyntax expression) =>
        expression is CallExpressionSyntax { Target: NameExpressionSyntax { IdentifierToken.Text: "range" } } call &&
        call.Arguments.Count is 2 or 3 &&
        call.Arguments.All(argument => argument is not NamedArgumentSyntax) &&
        !TryLookupVariable("range", out _) &&
        !TryResolveFunction("range", out _) &&
        TryResolveNativeFunction("range", out NativeFunctionDescriptor? native) && native is not null &&
        native.ModuleName == "std";

    // ───────────── Typing ─────────────

    private bool TryInferIteratorChainType(CallExpressionSyntax call, out string type)
    {
        type = FletTypeFacts.Any;
        if (!TryGetIteratorChain(call, out IteratorChain? chain) || chain is null)
            return false;
        type = PlanIteratorChain(chain, report: false)?.ResultType ?? FletTypeFacts.Any;
        return true;
    }

    /// <summary>
    /// Types every stage of <paramref name="chain"/>. With <paramref name="report"/>, reports what is wrong and still
    /// returns a plan when it can; null means the chain cannot be compiled at all.
    /// </summary>
    private ChainPlan? PlanIteratorChain(IteratorChain chain, bool report)
    {
        List<ChainStage> stages = [];
        string[] current = chain.ItemTypes;
        bool ok = true;
        foreach (ChainLink link in chain.Adapters)
        {
            ChainStage stage = new(link, current);
            ok &= PlanAdapter(stage, report);
            stages.Add(stage);
            current = stage.Output;
        }

        ChainStage? terminal = null;
        string resultType;
        string collectionType = FletTypeFacts.Any;
        if (chain.Terminal is null)
        {
            collectionType = MakeCollectedType(current, toSet: false);
            resultType = collectionType;
        }
        else
        {
            terminal = new ChainStage(chain.Terminal, current);
            ok &= PlanTerminal(terminal, report, out resultType, out collectionType);
            ok &= ValidateInPlaceChain(chain, terminal, report);
        }
        return ok ? new ChainPlan(chain, stages, terminal, resultType) { CollectionType = collectionType } : null;
    }

    /// <summary>
    /// <c>retain</c>, <c>replaceAll</c> and <c>forEach(ref s -&gt; ...)</c> change the source List in place: the
    /// source must be a List, not a read-only view, a Map or a range, and the values reaching them must still be its
    /// elements (FLET1352): <c>retain</c> and <c>replaceAll</c> stand alone, <c>ref</c> may follow filter, take, skip,
    /// takeWhile and skipWhile.
    /// </summary>
    private bool ValidateInPlaceChain(IteratorChain chain, ChainStage terminal, bool report)
    {
        string name = terminal.Link.Name;
        bool reference = name == "forEach" && terminal.Function?.IsReference == true;
        if (name is not ("retain" or "replaceAll") && !reference)
            return true;
        string sourceType = FletTypeFacts.GetNonNullableTypeName(chain.SourceType);
        string? problem = null;
        if (FletTypeFacts.IsReadOnlyListType(sourceType))
            problem = $"'{sourceType}' is a read-only view, so '{name}' cannot change it; mutate the List it views.";
        else if (chain.Range is not null)
            problem = $"'{name}' changes a List in place, and this chain's source is a range.";
        else if (!FletTypeFacts.IsListType(sourceType) && FletTypeFacts.GetRuntimeTypeName(sourceType) != FletTypeFacts.List)
            problem = $"'{name}' changes a List in place, and this chain's source is '{sourceType}'.";
        else if (!reference && chain.Adapters.Count > 0)
            problem = $"'{name}' changes the List it is called on, so it cannot follow '{chain.Adapters[^1].Name}'.";
        else if (reference && chain.Adapters.FirstOrDefault(adapter => !s_chainIdentityAdapters.Contains(adapter.Name)) is { } adapter)
            problem = $"A 'ref' parameter aliases the source List's element, which '{adapter.Name}' no longer gives.";
        else if (reference && terminal.Function!.Inline is { } lambda && IsCapturedByNestedFunction(lambda))
        {
            if (report)
            {
                Report("FLET1287", $"A closure may not capture the ref parameter '{lambda.Parameters[0].Identifier.Text}'.",
                    lambda.Span);
            }
            return false;
        }
        if (problem is null)
            return true;
        if (report)
            Report("FLET1352", problem, terminal.Link.Member.NameToken.Span);
        return false;
    }

    private static bool IsCapturedByNestedFunction(AnonymousFunctionExpressionSyntax lambda)
    {
        string name = lambda.Parameters[0].Identifier.Text;
        SyntaxNode body = (SyntaxNode?)lambda.ExpressionBody ?? lambda.Body!;
        return body.DescendantsAndSelf().OfType<AnonymousFunctionExpressionSyntax>().Any(nested =>
            nested.DescendantsAndSelf().OfType<NameExpressionSyntax>().Any(use => use.IdentifierToken.Text == name));
    }

    private static string MakeCollectedType(string[] values, bool toSet) =>
        values.Length == 2
            ? FletTypeFacts.MakeMapType(values[0], values[1])
            : toSet
                ? $"{FletTypeFacts.Set}<{values[0]}>"
                : FletTypeFacts.MakeListType(values[0]);

    private bool ExpectArguments(ChainStage stage, int count, bool report)
    {
        if (stage.Link.Call.Arguments.Count == count)
            return true;
        if (report)
        {
            Report("FLET1205",
                $"'{stage.Link.Name}' expects {count} argument(s), but received {stage.Link.Call.Arguments.Count}.",
                stage.Link.Call.Span);
        }
        return false;
    }

    private bool ExpectOneValue(ChainStage stage, bool report)
    {
        if (stage.Input.Length == 1)
            return true;
        if (report)
        {
            Report("FLET1350",
                $"'{stage.Link.Name}' takes a chain of one value per step, but this chain yields two " +
                $"({stage.Input[0]}, {stage.Input[1]}): map them to one value first.",
                stage.Link.Member.NameToken.Span);
        }
        return false;
    }

    private bool PlanAdapter(ChainStage stage, bool report)
    {
        CallExpressionSyntax call = stage.Link.Call;
        switch (stage.Link.Name)
        {
            case "map":
            {
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], stage.Input.Length, stage, report);
                stage.Output = [InferChainFunctionResult(stage.Function, stage.Input, report)];
                return true;
            }
            case "filter":
            case "takeWhile":
            case "skipWhile":
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], stage.Input.Length, stage, report);
                InferChainFunctionResult(stage.Function, stage.Input, report);
                return true;
            case "take":
            case "skip":
                if (!ExpectArguments(stage, 1, report))
                    return false;
                if (report)
                    ValidateTypeCompatibility(InferExpressionType(call.Arguments[0]), FletTypeFacts.Int, "parameter",
                        "count", call.Arguments[0].Span);
                return true;
            case "enumerate":
                if (!ExpectArguments(stage, 0, report) || !ExpectOneValue(stage, report))
                    return false;
                stage.Output = [FletTypeFacts.Int, stage.Input[0]];
                return true;
            case "zip":
            {
                if (!ExpectArguments(stage, 1, report) || !ExpectOneValue(stage, report))
                    return false;
                ExpressionSyntax other = call.Arguments[0];
                if (!TryGetOneValueIterable(other, out string otherItem, out CallExpressionSyntax? otherRange))
                {
                    if (report)
                    {
                        Report("FLET1350",
                            $"zip takes a List, Set, Deque or range(...) to walk beside this chain, but received " +
                            $"'{InferExpressionType(other)}'.", other.Span);
                    }
                    return false;
                }
                stage.InnerType = otherItem;
                stage.InnerRange = otherRange;
                stage.Output = [stage.Input[0], otherItem];
                return true;
            }
            case "flatMap":
            {
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], stage.Input.Length, stage, report);
                string inner = InferChainFunctionResult(stage.Function, stage.Input, report);
                string innerItem = FletTypeFacts.Any;
                if (inner != FletTypeFacts.Any && !TryGetOneValueCollectionItem(inner, out innerItem))
                {
                    if (report)
                    {
                        Report("FLET1350",
                            $"flatMap's function returns a List, Set or Deque whose values flow on, but this one " +
                            $"returns '{inner}'.", call.Arguments[0].Span);
                    }
                    return false;
                }
                stage.InnerType = innerItem;
                stage.Output = [innerItem];
                return true;
            }
        }
        return false;
    }

    private bool PlanTerminal(ChainStage stage, bool report, out string resultType, out string collectionType)
    {
        CallExpressionSyntax call = stage.Link.Call;
        string[] input = stage.Input;
        collectionType = FletTypeFacts.Any;
        resultType = FletTypeFacts.Any;
        switch (stage.Link.Name)
        {
            case "collect":
            case "toList":
                if (!ExpectArguments(stage, 0, report))
                    return false;
                if (stage.Link.Name == "toList" && !ExpectOneValue(stage, report))
                    return false;
                collectionType = MakeCollectedType(input, toSet: false);
                resultType = collectionType;
                return true;
            case "toSet":
                if (!ExpectArguments(stage, 0, report) || !ExpectOneValue(stage, report))
                    return false;
                collectionType = MakeCollectedType(input, toSet: true);
                resultType = collectionType;
                return true;
            case "count":
                resultType = FletTypeFacts.Int;
                return ExpectArguments(stage, 0, report);
            case "sum":
            {
                resultType = FletTypeFacts.Int;
                if (!ExpectArguments(stage, 0, report) || !ExpectOneValue(stage, report))
                    return false;
                string element = FletTypeFacts.GetNonNullableTypeName(input[0]);
                if (FletTypeFacts.IsIntegerType(element))
                    return true;
                if (FletTypeFacts.TryGetNumericType(element, out _) && !FletTypeFacts.IsIntegerType(element))
                {
                    resultType = FletTypeFacts.Float;
                    return true;
                }
                if (element is FletTypeFacts.Number or FletTypeFacts.Any || IsTypeParameterInScope(element))
                {
                    resultType = element == FletTypeFacts.Number ? FletTypeFacts.Number : FletTypeFacts.Any;
                    return true;
                }
                if (report)
                {
                    Report("FLET1351", $"sum() adds numbers, but this chain yields '{input[0]}' values; map them to " +
                        "numbers first, or fold them.", stage.Link.Member.NameToken.Span);
                }
                return false;
            }
            case "min":
            case "max":
            {
                if (!ExpectArguments(stage, 0, report) || !ExpectOneValue(stage, report))
                    return false;
                string element = FletTypeFacts.GetNonNullableTypeName(input[0]);
                resultType = MakeNullable(input[0]);
                if (element == FletTypeFacts.Any || IsTypeParameterInScope(element) ||
                    _currentModule.Newtypes.ContainsKey(element) || FletTypeFacts.IsOrderableKeyType(element) ||
                    element is FletTypeFacts.Duration or FletTypeFacts.Angle)
                {
                    return true;
                }
                if (report)
                {
                    Report("FLET1249", $"{stage.Link.Name}() orders numbers or Strings, so it cannot order the " +
                        $"'{element}' values of this chain; map them to a key first, or fold them.",
                        stage.Link.Member.NameToken.Span);
                }
                return false;
            }
            case "fold":
            {
                if (!ExpectArguments(stage, 2, report))
                    return false;
                string accumulator = InferExpressionType(call.Arguments[0]);
                if (accumulator == FletTypeFacts.Null)
                    accumulator = FletTypeFacts.Any;
                resultType = accumulator;
                string[] parameters = [accumulator, .. input];
                stage.Function = ReadChainFunction(call.Arguments[1], parameters.Length, stage, report);
                string body = InferChainFunctionResult(stage.Function, parameters, report);
                if (report)
                    ValidateTypeCompatibility(body, accumulator, "accumulator", "fold", call.Arguments[1].Span);
                return true;
            }
            case "reduce":
            {
                if (!ExpectArguments(stage, 1, report) || !ExpectOneValue(stage, report))
                    return false;
                resultType = MakeNullable(input[0]);
                stage.Function = ReadChainFunction(call.Arguments[0], 2, stage, report);
                string body = InferChainFunctionResult(stage.Function, [input[0], input[0]], report);
                if (report)
                    ValidateTypeCompatibility(body, input[0], "accumulator", "reduce", call.Arguments[0].Span);
                return true;
            }
            case "any":
            case "all":
                resultType = FletTypeFacts.Bool;
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], input.Length, stage, report);
                InferChainFunctionResult(stage.Function, input, report);
                return true;
            case "find":
                if (!ExpectArguments(stage, 1, report) || !ExpectOneValue(stage, report))
                    return false;
                resultType = MakeNullable(input[0]);
                stage.Function = ReadChainFunction(call.Arguments[0], 1, stage, report);
                InferChainFunctionResult(stage.Function, input, report);
                return true;
            case "retain":
            case "replaceAll":
            {
                resultType = FletTypeFacts.Void;
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], input.Length, stage, report);
                string result = InferChainFunctionResult(stage.Function, input, report);
                if (report && stage.Link.Name == "replaceAll" && input.Length == 1)
                    ValidateTypeCompatibility(result, input[0], "element", "replaceAll", call.Arguments[0].Span);
                return true;
            }
            case "forEach":
                resultType = FletTypeFacts.Void;
                if (!ExpectArguments(stage, 1, report))
                    return false;
                stage.Function = ReadChainFunction(call.Arguments[0], input.Length, stage, report);
                InferChainFunctionResult(stage.Function, input, report);
                return true;
        }
        return false;
    }

    private static string MakeNullable(string type) =>
        type is FletTypeFacts.Any or FletTypeFacts.Null || FletTypeFacts.IsNullableType(type) ? type : type + "?";

    /// <summary>The one value per step of a List, ReadList, Set, Deque (or other one-value collection), or range(...).</summary>
    private bool TryGetOneValueIterable(ExpressionSyntax expression, out string item, out CallExpressionSyntax? range)
    {
        range = null;
        if (IsStandardRangeCall(expression))
        {
            range = (CallExpressionSyntax)expression;
            item = FletTypeFacts.Int;
            return true;
        }
        string type = InferExpressionType(expression);
        if (type == FletTypeFacts.Any)
        {
            item = FletTypeFacts.Any;
            return true;
        }
        return TryGetOneValueCollectionItem(type, out item);
    }

    private static bool TryGetOneValueCollectionItem(string type, out string item)
    {
        item = FletTypeFacts.Any;
        if (FletTypeFacts.IsNullableType(type))
            return false;
        if (FletTypeFacts.TryGetListElementType(type, out item))
            return true;
        if (FletTypeFacts.GetRuntimeTypeName(type) == FletTypeFacts.List)
        {
            item = FletTypeFacts.Any;
            return true;
        }
        if (FletTypeFacts.TryGetMapTypes(type, out _, out _) ||
            FletTypeFacts.TryGetKeyedCollectionType(type, out _, out _, out _))
        {
            return false;
        }
        return IsIterableElementCollection(type, out item);
    }

    /// <summary>
    /// Reads a chain's function argument. A lambda with an expression body, or a block holding one <c>return e;</c>,
    /// is inlined; anything else is a function value, evaluated once and called per step.
    /// </summary>
    private ChainFunction ReadChainFunction(ExpressionSyntax argument, int arity, ChainStage stage, bool report)
    {
        if (argument is AnonymousFunctionExpressionSyntax lambda)
        {
            if (lambda.Parameters.Count != arity)
            {
                if (report)
                {
                    Report("FLET1350",
                        $"The function given to '{stage.Link.Name}' takes {arity} parameter(s) here " +
                        $"({DescribeChainShape(stage, arity)}), but this one takes {lambda.Parameters.Count}.",
                        argument.Span);
                }
                return new ChainFunction(argument, null, null);
            }
            bool allowsReference = stage.Link.Name == "forEach" && arity == 1;
            if (report && !allowsReference && lambda.Parameters.Any(parameter => parameter.IsReference))
            {
                Report("FLET1353",
                    $"A chain lambda's parameter can be 'ref' only in 'forEach', where it aliases the List's element; " +
                    $"'{stage.Link.Name}' gives it a value.", lambda.Parameters.First(parameter => parameter.IsReference).Span);
            }
            if (!lambda.IsAsync && lambda.Parameters.All(parameter => parameter.DefaultValue is null) &&
                TrySplitInlineBody(lambda, out IReadOnlyList<StatementSyntax> prefix, out ExpressionSyntax? body))
            {
                return new ChainFunction(argument, lambda, body, prefix);
            }
            if (report && lambda.Parameters.Any(parameter => parameter.IsReference))
            {
                Report("FLET1353",
                    "A 'ref' chain lambda is compiled in place, so its body cannot return early, break, continue or " +
                    "defer.", lambda.Span);
            }
            return new ChainFunction(argument, null, null);
        }

        if (report && FletTypeFacts.TryGetFunctionType(InferExpressionType(argument), out string[] parameters, out _) &&
            parameters.Length != arity)
        {
            Report("FLET1350",
                $"The function given to '{stage.Link.Name}' takes {arity} parameter(s) here " +
                $"({DescribeChainShape(stage, arity)}), but this one takes {parameters.Length}.", argument.Span);
        }
        return new ChainFunction(argument, null, null);
    }

    /// <summary>
    /// A lambda body compiled in place: an expression, or a block whose only <c>return</c> is its last statement (a
    /// <c>-&gt; { ... }</c> block's last expression is one). A body that returns early, breaks, continues or defers
    /// is called as a function value instead. A block that returns nothing has a null value.
    /// </summary>
    private static bool TrySplitInlineBody(AnonymousFunctionExpressionSyntax lambda,
        out IReadOnlyList<StatementSyntax> prefix, out ExpressionSyntax? body)
    {
        prefix = [];
        body = lambda.ExpressionBody;
        if (body is not null)
            return true;
        if (lambda.Body is not { } block)
            return false;
        IReadOnlyList<StatementSyntax> statements = block.Statements;
        int count = statements.Count;
        if (count > 0 && statements[^1] is ReturnStatementSyntax last)
        {
            body = last.Expression;
            count--;
        }
        List<StatementSyntax> before = [.. statements.Take(count)];
        if (before.Any(statement => statement.DescendantsAndSelf().Any(node => node is ReturnStatementSyntax or
                BreakStatementSyntax or ContinueStatementSyntax or DeferStatementSyntax)))
        {
            body = null;
            return false;
        }
        prefix = before;
        return true;
    }

    private static string DescribeChainShape(ChainStage stage, int arity) =>
        arity == stage.Input.Length
            ? stage.Input.Length == 1 ? "one value per step" : "two values per step"
            : stage.Link.Name == "fold" ? "the accumulator, then the step's values" : "the accumulator and a value";

    /// <summary>
    /// The type a chain function returns for steps of <paramref name="input"/> types. An inline lambda's body is
    /// typed with its parameters bound to those types; an annotated parameter must accept its value (FLET1216).
    /// </summary>
    private string InferChainFunctionResult(ChainFunction function, string[] input, bool report)
    {
        if (function.Inline is { } lambda)
        {
            Dictionary<string, VariableSymbol> scope = new(StringComparer.Ordinal);
            for (int index = 0; index < lambda.Parameters.Count && index < input.Length; index++)
            {
                ParameterSyntax parameter = lambda.Parameters[index];
                string type = parameter.Type is null ? input[index] : ResolveVisibleTypeName(_currentModule, parameter.Type.Name);
                if (report && parameter.Type is not null && !IsTypeAssignableTo(input[index], type))
                {
                    Report("FLET1216",
                        $"Parameter '{parameter.Identifier.Text}' expects '{type}', but this chain gives it " +
                        $"'{input[index]}'.", parameter.Span);
                }
                scope[parameter.Identifier.Text] = new VariableSymbol(-1, true, VariableStorage.Local, type, type);
            }
            _scopes.Add(scope);
            try
            {
                // The block's own locals, typed as their declarations say, so its last expression can use them.
                foreach (StatementSyntax statement in function.Prefix)
                {
                    if (statement is VariableDeclarationSyntax { Initializer: { } initializer } declaration)
                    {
                        string localType = declaration.Type is null
                            ? InferExpressionType(initializer)
                            : ResolveVisibleTypeName(_currentModule, declaration.Type.Name);
                        scope[declaration.Identifier.Text] =
                            new VariableSymbol(-1, false, VariableStorage.Local, localType, localType);
                    }
                }
                if (function.InlineBody is null)
                    return FletTypeFacts.Void;
                string bodyType = InferExpressionType(function.InlineBody);
                if (lambda.ReturnType is null)
                    return bodyType;
                string declared = ResolveVisibleTypeName(_currentModule, lambda.ReturnType.Name);
                return declared;
            }
            finally
            {
                _scopes.RemoveAt(_scopes.Count - 1);
            }
        }

        if (function.Argument is AnonymousFunctionExpressionSyntax block)
        {
            return block.ReturnType is null ? FletTypeFacts.Any : ResolveVisibleTypeName(_currentModule, block.ReturnType.Name);
        }
        string valueType = InferExpressionType(function.Argument);
        if (FletTypeFacts.TryGetFunctionType(valueType, out _, out string result))
            return result;
        if (report && valueType != FletTypeFacts.Any)
        {
            Report("FLET1216", $"A chain's function argument must be a function, but this is '{valueType}'.",
                function.Argument.Span);
        }
        return FletTypeFacts.Any;
    }

    // ───────────── Emission ─────────────

    private bool TryCompileIteratorChain(CallExpressionSyntax call)
    {
        if (!TryGetIteratorChain(call, out IteratorChain? chain) || chain is null)
            return false;
        ChainPlan? plan = PlanIteratorChain(chain, report: true);
        if (plan is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        _compiledChains[call] = plan;
        CompileIteratorChain(plan);
        return true;
    }

    /// <summary>The chains compiled so far, for the real-time check, which reads syntax after compilation.</summary>
    private readonly Dictionary<CallExpressionSyntax, ChainPlan> _compiledChains = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A chain in a real-time callback: allowed when it allocates nothing and calls nothing dynamically, which is when
    /// every function is compiled in place and the terminal does not collect.
    /// </summary>
    private bool TryValidateRealTimeChain(CallExpressionSyntax call, HashSet<int> visitedFunctions)
    {
        // The callbacks are checked before the functions' bodies are compiled, so a chain in one is planned here,
        // silently: its errors are reported when it is compiled.
        if (!_compiledChains.TryGetValue(call, out ChainPlan? plan))
        {
            if (!TryGetIteratorChain(call, out IteratorChain? found) || PlanIteratorChain(found!, report: false) is not { } planned)
                return false;
            plan = planned;
        }
        IteratorChain chain = plan.Chain;
        if (chain.Range is { } range)
        {
            foreach (ExpressionSyntax argument in range.Arguments)
                ValidateRealTimeExpression(argument, visitedFunctions);
        }
        else
        {
            ValidateRealTimeExpression(chain.Source, visitedFunctions);
        }
        IEnumerable<ChainStage> stages = plan.Terminal is null ? plan.Stages : [.. plan.Stages, plan.Terminal];
        foreach (ChainStage stage in stages)
        {
            foreach (ExpressionSyntax argument in stage.Link.Call.Arguments)
            {
                if (stage.Function is { } function && ReferenceEquals(function.Argument, argument))
                {
                    if (function.Inline is not null)
                    {
                        foreach (StatementSyntax statement in function.Prefix)
                            ValidateRealTimeStatement(statement, visitedFunctions);
                        if (function.InlineBody is not null)
                            ValidateRealTimeExpression(function.InlineBody, visitedFunctions);
                    }
                    else
                    {
                        Report("FLET5004",
                            $"'{stage.Link.Name}' calls this function value dynamically, which is not allowed in a " +
                            "real-time callback; write the lambda in the chain, with an expression body.",
                            argument.Span);
                    }
                    continue;
                }
                if (stage.InnerRange is { } innerRange && ReferenceEquals(innerRange, argument))
                {
                    foreach (ExpressionSyntax rangeArgument in innerRange.Arguments)
                        ValidateRealTimeExpression(rangeArgument, visitedFunctions);
                    continue;
                }
                ValidateRealTimeExpression(argument, visitedFunctions);
            }
            if (stage.Link.Name == "flatMap")
            {
                Report("FLET5004", "flatMap iterates the collections its function returns, which allocate; it is " +
                    "not allowed in a real-time callback.", stage.Link.Member.NameToken.Span);
            }
        }
        if (plan.Terminal is null || plan.Terminal.Link.Name is "collect" or "toList" or "toSet")
        {
            Report("FLET5004", "Collecting a chain allocates a collection and is not allowed in a real-time " +
                "callback; end it with sum, count, fold, min, max, any, all, find or forEach.",
                plan.Terminal?.Link.Member.NameToken.Span ?? call.Span);
        }
        return true;
    }

    private sealed class ChainLoop
    {
        public List<int> NextPatches { get; } = [];
    }

    private void CompileIteratorChain(ChainPlan plan)
    {
        IteratorChain chain = plan.Chain;
        TextSpan span = chain.Outer.Span;
        List<int> exitPatches = [];

        // 1. The source, evaluated first.
        VariableSymbol? collection = null, version = null, index, end = null, step = null;
        if (chain.Range is { } range)
        {
            (index, end, step) = EmitRangeCounter(range);
        }
        else
        {
            collection = AllocateTemporary("chain-source", chain.SourceType);
            version = AllocateTemporary("chain-version", FletTypeFacts.Int);
            index = AllocateTemporary("chain-index", FletTypeFacts.Int);
            CompileExpression(chain.Source);
            EmitStore(collection, chain.Source.Span);
            EmitLoad(collection, chain.Source.Span);
            Emit(OpCode.GetIterationVersion, chain.Source.Span);
            EmitStore(version, chain.Source.Span);
            EmitInt(0, chain.Source.Span);
            EmitStore(index, chain.Source.Span);
        }

        plan.Source = collection;
        plan.Index = index;
        plan.Version = version;

        // 2. Every argument that is not an inline lambda, left to right.
        foreach (ChainStage stage in plan.Stages)
            PrepareChainStage(stage);
        if (plan.Terminal is not null)
            PrepareChainStage(plan.Terminal);

        // 3. The terminal's state.
        VariableSymbol? accumulator = null, has = null;
        if (plan.Terminal is null || plan.Terminal.Link.Name is "collect" or "toList" or "toSet")
        {
            accumulator = AllocateTemporary("chain-collected", plan.CollectionType);
            EmitEmptyCollected(plan.CollectionType, span);
            // Checked as `List<T> collected = []` is, which is what tells the typed tiers the element type.
            EmitTypeCheck(plan.CollectionType, span);
            EmitStore(accumulator, span);
        }
        else
        {
            ChainStage terminal = plan.Terminal;
            switch (terminal.Link.Name)
            {
                case "count":
                    accumulator = AllocateTemporary("chain-count", FletTypeFacts.Int);
                    EmitInt(0, span);
                    EmitStore(accumulator, span);
                    break;
                case "sum" when plan.ResultType == FletTypeFacts.Float:
                    plan.Lanes = new VariableSymbol[FloatSumLanes];
                    for (int lane = 0; lane < FloatSumLanes; lane++)
                    {
                        plan.Lanes[lane] = AllocateTemporary("chain-sum", plan.ResultType);
                        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromFloat(0.0)), span);
                        EmitStore(plan.Lanes[lane], span);
                    }
                    accumulator = plan.Lanes[0];
                    break;
                case "sum":
                    accumulator = AllocateTemporary("chain-sum", plan.ResultType);
                    Emit(OpCode.LoadConstant, AddConstant(plan.ResultType == FletTypeFacts.Float
                        ? FletValue.FromFloat(0.0)
                        : FletValue.FromInteger(0)), span);
                    EmitStore(accumulator, span);
                    break;
                case "min":
                case "max":
                case "reduce":
                case "find":
                    accumulator = AllocateTemporary("chain-result", plan.ResultType);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
                    // Typed as the declaration `T? result = null` is, so the typed tiers hold a T?, not an Any.
                    EmitTypeCheck(plan.ResultType, span);
                    EmitStore(accumulator, span);
                    if (terminal.Link.Name != "find")
                    {
                        has = AllocateTemporary("chain-has", FletTypeFacts.Bool);
                        Emit(OpCode.LoadConstant, AddConstant(FletValue.False), span);
                        EmitStore(has, span);
                    }
                    break;
                case "fold":
                    accumulator = AllocateTemporary("chain-fold", plan.ResultType);
                    CompileExpression(terminal.Link.Call.Arguments[0]);
                    EmitStore(accumulator, terminal.Link.Call.Arguments[0].Span);
                    break;
                case "retain":
                    accumulator = AllocateTemporary("chain-kept", FletTypeFacts.Int);
                    EmitInt(0, span);
                    EmitStore(accumulator, span);
                    break;
                case "any":
                case "all":
                    accumulator = AllocateTemporary("chain-result", FletTypeFacts.Bool);
                    Emit(OpCode.LoadConstant, AddConstant(terminal.Link.Name == "all" ? FletValue.True : FletValue.False), span);
                    EmitStore(accumulator, span);
                    break;
            }
        }

        // 4. The loop over the source: for a Float sum, blocks of eight first, then one step at a time. An inline
        // lambda is compiled once per step of a block and once more for the loop, and reports the same diagnostics
        // each time: only the first report of each is kept.
        int reported = _diagnostics.Count, warned = _warnings.Count;
        bool unrolled = CanUnrollFloatSum(plan);
        if (unrolled)
            EmitFloatSumBlocks(plan, collection!, index, version!, exitPatches, accumulator);
        if (unrolled)
            _unrolledChainDepth++;
        ChainLoop loop = new();
        // The source's own test comes first, as a for loop's does: the C backend proves `index += 1` cannot overflow
        // only when the header opens with `index < count`. The take checks follow; neither test has an effect.
        int header = _instructions.Count;
        if (chain.Range is not null)
        {
            EmitRangeCondition(index, end!, step!, chain.Range.Span);
        }
        else
        {
            EmitLoad(index, span);
            EmitLoad(collection!, span);
            EmitLoad(version!, span);
            Emit(OpCode.GetIterationCount, chain.Source.Span);
            Emit(OpCode.Less, span);
        }
        exitPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
        EmitTakeChecks(plan, fromStage: 0, exitPatches);

        VariableSymbol[] values;
        if (chain.Range is not null)
        {
            VariableSymbol item = AllocateTemporary("chain-item", FletTypeFacts.Int);
            EmitLoad(index, chain.Range.Span);
            ReserveFreshLoopCell(item, chain.Range.Span, includeGlobal: true);
            EmitStore(item, chain.Range.Span);
            values = [item];
        }
        else
        {
            VariableSymbol item = AllocateTemporary("chain-item", chain.ItemTypes[0]);
            EmitLoad(collection!, chain.Source.Span);
            EmitLoad(index, chain.Source.Span);
            EmitLoad(version!, chain.Source.Span);
            Emit(OpCode.GetIterationItem, chain.Source.Span);
            EmitCopyIfStruct(chain.ItemTypes[0], chain.Source.Span);
            ReserveFreshLoopCell(item, chain.Source.Span, includeGlobal: true);
            EmitStore(item, chain.Source.Span);
            if (chain.ItemTypes.Length == 2)
            {
                VariableSymbol value = AllocateTemporary("chain-value", chain.ItemTypes[1]);
                EmitLoad(collection!, chain.Source.Span);
                EmitLoad(index, chain.Source.Span);
                EmitLoad(version!, chain.Source.Span);
                Emit(OpCode.GetIterationValue, chain.Source.Span);
                EmitCopyIfStruct(chain.ItemTypes[1], chain.Source.Span);
                ReserveFreshLoopCell(value, chain.Source.Span, includeGlobal: true);
                EmitStore(value, chain.Source.Span);
                values = [item, value];
            }
            else
            {
                values = [item];
            }
        }

        EmitChainStages(plan, 0, values, loop, exitPatches, accumulator, has);
        if (unrolled)
        {
            _unrolledChainDepth--;
            _diagnostics.RemoveRepeatsFrom(reported);
            RemoveRepeatedWarnings(warned);
        }

        // The source's next step.
        foreach (int patch in loop.NextPatches)
            PatchJump(patch, _instructions.Count);
        EmitLoad(index, span);
        if (chain.Range is not null)
            EmitLoad(step!, span);
        else
            EmitInt(1, span);
        Emit(OpCode.Add, span);
        EmitStore(index, span);
        Emit(OpCode.Jump, header, span);

        // 5. The result.
        foreach (int patch in exitPatches)
            PatchJump(patch, _instructions.Count);
        if (plan.Terminal?.Link.Name == "retain")
        {
            // The kept elements were moved to the front; what is past them goes.
            EmitLoad(collection!, span);
            EmitLoad(accumulator!, span);
            EmitListMethod("truncate", 1, span);
            Emit(OpCode.Pop, span);
            accumulator = null;
        }
        if (plan.Lanes.Length == FloatSumLanes)
            EmitFloatSumLanesMeet(plan.Lanes, span);
        else if (accumulator is null)
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        else
            EmitLoad(accumulator, span);
    }

    /// <summary>Pushes ((0 + 4) + (2 + 6)) + ((1 + 5) + (3 + 7)) of a Float sum's lanes.</summary>
    private void EmitFloatSumLanesMeet(VariableSymbol[] lanes, TextSpan span)
    {
        foreach (int[] quad in (int[][])[[0, 4, 2, 6], [1, 5, 3, 7]])
        {
            EmitLoad(lanes[quad[0]], span);
            EmitLoad(lanes[quad[1]], span);
            Emit(OpCode.Add, span);
            EmitLoad(lanes[quad[2]], span);
            EmitLoad(lanes[quad[3]], span);
            Emit(OpCode.Add, span);
            Emit(OpCode.Add, span);
        }
        Emit(OpCode.Add, span);
    }

    /// <summary>Drops the warnings from <paramref name="start"/> on that repeat one reported before them.</summary>
    private void RemoveRepeatedWarnings(int start)
    {
        HashSet<Froglet.Diagnostics.Diagnostic> seen = [.. _warnings.Take(start)];
        int kept = start;
        for (int at = start; at < _warnings.Count; at++)
        {
            if (seen.Add(_warnings[at]))
                _warnings[kept++] = _warnings[at];
        }
        _warnings.RemoveRange(kept, _warnings.Count - kept);
    }

    private void EmitInt(long value, TextSpan span) =>
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(value)), span);

    /// <summary>A range's counter, end and checked step, as <c>for (i in a..b step s)</c> keeps them.</summary>
    private (VariableSymbol Index, VariableSymbol End, VariableSymbol Step) EmitRangeCounter(CallExpressionSyntax range)
    {
        VariableSymbol index = AllocateTemporary("chain-range-index", FletTypeFacts.Int);
        VariableSymbol end = AllocateTemporary("chain-range-end", FletTypeFacts.Int);
        VariableSymbol step = AllocateTemporary("chain-range-step", FletTypeFacts.Int);
        ExpressionSyntax start = range.Arguments[0];
        ExpressionSyntax stop = range.Arguments[1];
        ValidateTypeCompatibility(InferExpressionType(start), FletTypeFacts.Int, "parameter", "start", start.Span);
        ValidateTypeCompatibility(InferExpressionType(stop), FletTypeFacts.Int, "parameter", "end", stop.Span);
        CompileExpression(start);
        EmitTypeCheck(FletTypeFacts.Int, start.Span);
        EmitStore(index, start.Span);
        CompileExpression(stop);
        EmitTypeCheck(FletTypeFacts.Int, stop.Span);
        EmitStore(end, stop.Span);
        if (range.Arguments.Count == 3)
        {
            ExpressionSyntax stepExpression = range.Arguments[2];
            ValidateTypeCompatibility(InferExpressionType(stepExpression), FletTypeFacts.Int, "parameter", "step",
                stepExpression.Span);
            if (stepExpression is LiteralExpressionSyntax { Value: long zero } && zero == 0)
                Report("FLET1221", "A range step cannot be zero.", stepExpression.Span);
            CompileExpression(stepExpression);
            EmitTypeCheck(FletTypeFacts.Int, stepExpression.Span);
        }
        else
        {
            EmitInt(1, range.Span);
        }
        Emit(OpCode.CheckRangeStep, range.Span);
        EmitStore(step, range.Span);
        return (index, end, step);
    }

    /// <summary>Pushes whether a range counter is still inside its range: below the end going up, above it going down.</summary>
    private void EmitRangeCondition(VariableSymbol index, VariableSymbol end, VariableSymbol step, TextSpan span)
    {
        EmitLoad(step, span);
        EmitInt(0, span);
        Emit(OpCode.Greater, span);
        int descending = EmitJump(OpCode.JumpIfFalse, span);
        EmitLoad(index, span);
        EmitLoad(end, span);
        Emit(OpCode.Less, span);
        int past = EmitJump(OpCode.Jump, span);
        PatchJump(descending, _instructions.Count);
        EmitLoad(index, span);
        EmitLoad(end, span);
        Emit(OpCode.Greater, span);
        PatchJump(past, _instructions.Count);
    }

    /// <summary>
    /// Evaluates what a stage needs before the loop, in source order: a function value, take's or skip's count,
    /// zip's other collection.
    /// </summary>
    private void PrepareChainStage(ChainStage stage)
    {
        CallExpressionSyntax call = stage.Link.Call;
        if (stage.Function is { Inline: null } function)
        {
            VariableSymbol value = AllocateTemporary("chain-function", InferExpressionType(function.Argument));
            if (function.Argument is AnonymousFunctionExpressionSyntax lambda)
            {
                string[] types = stage.Link.Name switch
                {
                    "fold" => [InferExpressionType(call.Arguments[0]), .. stage.Input],
                    "reduce" => [stage.Input[0], stage.Input[0]],
                    _ => stage.Input
                };
                CompileAnonymousFunction(lambda, types);
            }
            else
            {
                CompileExpression(function.Argument);
            }
            EmitStore(value, function.Argument.Span);
            function.Value = value;
        }

        switch (stage.Link.Name)
        {
            case "take":
            case "skip":
            {
                ExpressionSyntax count = call.Arguments[0];
                stage.Limit = AllocateTemporary("chain-limit", FletTypeFacts.Int);
                stage.Count = AllocateTemporary("chain-counted", FletTypeFacts.Int);
                CompileExpression(count);
                EmitTypeCheck(FletTypeFacts.Int, count.Span);
                EmitStore(stage.Limit, count.Span);
                EmitInt(0, count.Span);
                EmitStore(stage.Count, count.Span);
                break;
            }
            case "skipWhile":
                stage.Flag = AllocateTemporary("chain-skipping", FletTypeFacts.Bool);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.True), call.Span);
                EmitStore(stage.Flag, call.Span);
                break;
            case "enumerate":
                stage.Count = AllocateTemporary("chain-position", FletTypeFacts.Int);
                EmitInt(0, call.Span);
                EmitStore(stage.Count, call.Span);
                break;
            case "zip":
            {
                ExpressionSyntax other = call.Arguments[0];
                if (stage.InnerRange is { } range)
                {
                    (stage.OtherIndex, stage.OtherEnd, stage.OtherStep) = EmitRangeCounter(range);
                    break;
                }
                stage.Other = AllocateTemporary("chain-other", InferExpressionType(other));
                stage.OtherVersion = AllocateTemporary("chain-other-version", FletTypeFacts.Int);
                stage.OtherIndex = AllocateTemporary("chain-other-index", FletTypeFacts.Int);
                CompileExpression(other);
                EmitStore(stage.Other, other.Span);
                EmitLoad(stage.Other, other.Span);
                Emit(OpCode.GetIterationVersion, other.Span);
                EmitStore(stage.OtherVersion, other.Span);
                EmitInt(0, other.Span);
                EmitStore(stage.OtherIndex, other.Span);
                break;
            }
        }
    }

    /// <summary>
    /// At a loop's header: leaves the whole chain once a <c>take</c> from <paramref name="fromStage"/> on has let its
    /// count through, so nothing before it is evaluated for a step it would not let through.
    /// </summary>
    private void EmitTakeChecks(ChainPlan plan, int fromStage, List<int> exitPatches)
    {
        for (int index = fromStage; index < plan.Stages.Count; index++)
        {
            ChainStage stage = plan.Stages[index];
            if (stage.Link.Name != "take")
                continue;
            EmitLoad(stage.Count!, stage.Link.Call.Span);
            EmitLoad(stage.Limit!, stage.Link.Call.Span);
            Emit(OpCode.Less, stage.Link.Call.Span);
            exitPatches.Add(EmitJump(OpCode.JumpIfFalse, stage.Link.Call.Span));
        }
    }

    private void EmitChainStages(ChainPlan plan, int first, VariableSymbol[] values, ChainLoop loop,
        List<int> exitPatches, VariableSymbol? accumulator, VariableSymbol? has)
    {
        for (int stageIndex = first; stageIndex < plan.Stages.Count; stageIndex++)
        {
            ChainStage stage = plan.Stages[stageIndex];
            TextSpan span = stage.Link.Call.Span;
            switch (stage.Link.Name)
            {
                case "map":
                {
                    VariableSymbol mapped = AllocateTemporary("chain-mapped", stage.Output[0]);
                    EmitApplyChainFunction(stage.Function!, values, stage.Input, stage.Output[0]);
                    ReserveFreshLoopCell(mapped, span, includeGlobal: true);
                    EmitStore(mapped, span);
                    values = [mapped];
                    break;
                }
                case "filter":
                    EmitApplyChainFunction(stage.Function!, values, stage.Input);
                    loop.NextPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                    break;
                case "take":
                    EmitLoad(stage.Count!, span);
                    EmitInt(1, span);
                    Emit(OpCode.Add, span);
                    EmitStore(stage.Count!, span);
                    break;
                case "skip":
                {
                    EmitLoad(stage.Count!, span);
                    EmitLoad(stage.Limit!, span);
                    Emit(OpCode.Less, span);
                    int past = EmitJump(OpCode.JumpIfFalse, span);
                    EmitLoad(stage.Count!, span);
                    EmitInt(1, span);
                    Emit(OpCode.Add, span);
                    EmitStore(stage.Count!, span);
                    loop.NextPatches.Add(EmitJump(OpCode.Jump, span));
                    PatchJump(past, _instructions.Count);
                    break;
                }
                case "takeWhile":
                    EmitApplyChainFunction(stage.Function!, values, stage.Input);
                    exitPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                    break;
                case "skipWhile":
                {
                    EmitLoad(stage.Flag!, span);
                    int past = EmitJump(OpCode.JumpIfFalse, span);
                    EmitApplyChainFunction(stage.Function!, values, stage.Input);
                    int stop = EmitJump(OpCode.JumpIfFalse, span);
                    loop.NextPatches.Add(EmitJump(OpCode.Jump, span));
                    PatchJump(stop, _instructions.Count);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.False), span);
                    EmitStore(stage.Flag!, span);
                    PatchJump(past, _instructions.Count);
                    break;
                }
                case "enumerate":
                {
                    VariableSymbol position = AllocateTemporary("chain-index-value", FletTypeFacts.Int);
                    EmitLoad(stage.Count!, span);
                    ReserveFreshLoopCell(position, span, includeGlobal: true);
                    EmitStore(position, span);
                    EmitLoad(stage.Count!, span);
                    EmitInt(1, span);
                    Emit(OpCode.Add, span);
                    EmitStore(stage.Count!, span);
                    values = [position, values[0]];
                    break;
                }
                case "zip":
                {
                    VariableSymbol other = AllocateTemporary("chain-zipped", stage.InnerType);
                    if (stage.InnerRange is not null)
                    {
                        EmitRangeCondition(stage.OtherIndex!, stage.OtherEnd!, stage.OtherStep!, span);
                        exitPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                        EmitLoad(stage.OtherIndex!, span);
                        ReserveFreshLoopCell(other, span, includeGlobal: true);
                        EmitStore(other, span);
                        EmitLoad(stage.OtherIndex!, span);
                        EmitLoad(stage.OtherStep!, span);
                    }
                    else
                    {
                        EmitLoad(stage.OtherIndex!, span);
                        EmitLoad(stage.Other!, span);
                        EmitLoad(stage.OtherVersion!, span);
                        Emit(OpCode.GetIterationCount, span);
                        Emit(OpCode.Less, span);
                        exitPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                        EmitLoad(stage.Other!, span);
                        EmitLoad(stage.OtherIndex!, span);
                        EmitLoad(stage.OtherVersion!, span);
                        Emit(OpCode.GetIterationItem, span);
                        EmitCopyIfStruct(stage.InnerType, span);
                        ReserveFreshLoopCell(other, span, includeGlobal: true);
                        EmitStore(other, span);
                        EmitLoad(stage.OtherIndex!, span);
                        EmitInt(1, span);
                    }
                    Emit(OpCode.Add, span);
                    EmitStore(stage.OtherIndex!, span);
                    values = [values[0], other];
                    break;
                }
                case "flatMap":
                {
                    VariableSymbol inner = AllocateTemporary("chain-inner", InferChainInnerType(stage));
                    VariableSymbol innerVersion = AllocateTemporary("chain-inner-version", FletTypeFacts.Int);
                    VariableSymbol innerIndex = AllocateTemporary("chain-inner-index", FletTypeFacts.Int);
                    EmitApplyChainFunction(stage.Function!, values, stage.Input, inner.InferredTypeName);
                    EmitStore(inner, span);
                    EmitLoad(inner, span);
                    Emit(OpCode.GetIterationVersion, span);
                    EmitStore(innerVersion, span);
                    EmitInt(0, span);
                    EmitStore(innerIndex, span);

                    ChainLoop innerLoop = new();
                    int innerHeader = _instructions.Count;
                    EmitLoad(innerIndex, span);
                    EmitLoad(inner, span);
                    EmitLoad(innerVersion, span);
                    Emit(OpCode.GetIterationCount, span);
                    Emit(OpCode.Less, span);
                    int innerEnd = EmitJump(OpCode.JumpIfFalse, span);
                    EmitTakeChecks(plan, stageIndex + 1, exitPatches);
                    VariableSymbol item = AllocateTemporary("chain-inner-item", stage.InnerType);
                    EmitLoad(inner, span);
                    EmitLoad(innerIndex, span);
                    EmitLoad(innerVersion, span);
                    Emit(OpCode.GetIterationItem, span);
                    EmitCopyIfStruct(stage.InnerType, span);
                    ReserveFreshLoopCell(item, span, includeGlobal: true);
                    EmitStore(item, span);

                    EmitChainStages(plan, stageIndex + 1, [item], innerLoop, exitPatches, accumulator, has);

                    foreach (int patch in innerLoop.NextPatches)
                        PatchJump(patch, _instructions.Count);
                    EmitLoad(innerIndex, span);
                    EmitInt(1, span);
                    Emit(OpCode.Add, span);
                    EmitStore(innerIndex, span);
                    Emit(OpCode.Jump, innerHeader, span);
                    PatchJump(innerEnd, _instructions.Count);
                    return;
                }
            }
        }

        EmitChainTerminalStep(plan, values, loop, exitPatches, accumulator, has);
    }

    private string InferChainInnerType(ChainStage stage)
    {
        string type = InferChainFunctionResult(stage.Function!, stage.Input, report: false);
        return type;
    }

    private void EmitChainTerminalStep(ChainPlan plan, VariableSymbol[] values, ChainLoop loop, List<int> exitPatches,
        VariableSymbol? accumulator, VariableSymbol? has)
    {
        ChainStage? terminal = plan.Terminal;
        TextSpan span = terminal?.Link.Call.Span ?? plan.Chain.Outer.Span;
        string name = terminal?.Link.Name ?? "collect";
        switch (name)
        {
            case "collect":
            case "toList":
            case "toSet":
                EmitLoad(accumulator!, span);
                foreach (VariableSymbol value in values)
                    EmitLoad(value, span);
                EmitCollectedAdd(plan.CollectionType, values.Length, span);
                Emit(OpCode.Pop, span);
                return;
            case "count":
                EmitLoad(accumulator!, span);
                EmitInt(1, span);
                Emit(OpCode.Add, span);
                EmitStore(accumulator!, span);
                return;
            case "sum" when plan.BlockLane >= 0:
                // In a block of eight, step k adds to lane k, which stays where it is.
                EmitLoad(plan.Lanes[plan.BlockLane], span);
                EmitLoad(values[0], span);
                Emit(OpCode.Add, span);
                EmitStore(plan.Lanes[plan.BlockLane], span);
                return;
            case "sum" when plan.Lanes.Length == FloatSumLanes:
                // The front lane takes the value and moves to the back; the others move up one.
                EmitLoad(plan.Lanes[0], span);
                EmitLoad(values[0], span);
                Emit(OpCode.Add, span);
                for (int lane = 1; lane < FloatSumLanes; lane++)
                {
                    EmitLoad(plan.Lanes[lane], span);
                    EmitStore(plan.Lanes[lane - 1], span);
                }
                EmitStore(plan.Lanes[FloatSumLanes - 1], span);
                return;
            case "sum":
                EmitLoad(accumulator!, span);
                EmitLoad(values[0], span);
                Emit(OpCode.Add, span);
                EmitStore(accumulator!, span);
                return;
            case "min":
            case "max":
            {
                // min keeps the first of equal values, max the last, as Rust's do.
                EmitLoad(has!, span);
                int first = EmitJump(OpCode.JumpIfFalse, span);
                EmitLoad(values[0], span);
                EmitLoad(accumulator!, span);
                Emit(name == "min" ? OpCode.Less : OpCode.GreaterOrEqual, span);
                loop.NextPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                PatchJump(first, _instructions.Count);
                EmitLoad(values[0], span);
                EmitStore(accumulator!, span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.True), span);
                EmitStore(has!, span);
                return;
            }
            case "fold":
                EmitApplyChainFunction(terminal!.Function!, [accumulator!, .. values],
                    [plan.ResultType, .. terminal.Input], plan.ResultType);
                EmitStore(accumulator!, span);
                return;
            case "reduce":
            {
                EmitLoad(has!, span);
                int first = EmitJump(OpCode.JumpIfFalse, span);
                EmitApplyChainFunction(terminal!.Function!, [accumulator!, values[0]],
                    [FletTypeFacts.GetNonNullableTypeName(plan.ResultType), terminal.Input[0]], terminal.Input[0]);
                EmitStore(accumulator!, span);
                loop.NextPatches.Add(EmitJump(OpCode.Jump, span));
                PatchJump(first, _instructions.Count);
                EmitLoad(values[0], span);
                EmitStore(accumulator!, span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.True), span);
                EmitStore(has!, span);
                return;
            }
            case "any":
            case "all":
            {
                EmitApplyChainFunction(terminal!.Function!, values, terminal.Input);
                if (name == "all")
                    Emit(OpCode.Not, span);
                loop.NextPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                Emit(OpCode.LoadConstant, AddConstant(name == "any" ? FletValue.True : FletValue.False), span);
                EmitStore(accumulator!, span);
                exitPatches.Add(EmitJump(OpCode.Jump, span));
                return;
            }
            case "find":
                EmitApplyChainFunction(terminal!.Function!, values, terminal.Input);
                loop.NextPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                EmitLoad(values[0], span);
                EmitStore(accumulator!, span);
                exitPatches.Add(EmitJump(OpCode.Jump, span));
                return;
            case "forEach":
                if (terminal!.Function!.IsReference && plan.Source is not null)
                {
                    // The body changes the step's copy; then source[index] = copy, the one write the loop allows
                    // itself. A body that changed the List some other way fails the check first (FLET2504).
                    EmitApplyChainFunction(terminal.Function, values, terminal.Input, referencePlan: plan);
                    Emit(OpCode.Pop, span);
                    EmitCheckIterationVersion(plan, span);
                    EmitLoad(plan.Source, span);
                    EmitLoad(plan.Index!, span);
                    Emit(OpCode.CreateIndexReference, span);
                    EmitLoad(values[0], span);
                    Emit(OpCode.StoreReferenceDiscard, span);
                    EmitTakeIterationVersion(plan, span);
                    return;
                }
                EmitApplyChainFunction(terminal.Function!, values, terminal.Input);
                Emit(OpCode.Pop, span);
                return;
            case "retain":
            {
                // if (f(item)) { source[kept] = item; kept += 1; }
                EmitApplyChainFunction(terminal!.Function!, values, terminal.Input);
                loop.NextPatches.Add(EmitJump(OpCode.JumpIfFalse, span));
                EmitCheckIterationVersion(plan, span);
                EmitLoad(plan.Source!, span);
                EmitLoad(accumulator!, span);
                Emit(OpCode.CreateIndexReference, span);
                EmitLoad(values[0], span);
                Emit(OpCode.StoreReferenceDiscard, span);
                EmitLoad(accumulator!, span);
                EmitInt(1, span);
                Emit(OpCode.Add, span);
                EmitStore(accumulator!, span);
                EmitTakeIterationVersion(plan, span);
                return;
            }
            case "replaceAll":
            {
                // source[index] = f(item), checked against changes f made to the List first.
                string element = terminal!.Input[0];
                string result = InferChainFunctionResult(terminal.Function!, terminal.Input, report: false);
                VariableSymbol replacement = AllocateTemporary("chain-replacement", element);
                EmitApplyChainFunction(terminal.Function!, values, terminal.Input, element);
                if (TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(result, element))
                    EmitTypeCheck(element, span);
                EmitCopyIfStruct(SelectCopyType(element, result), span);
                EmitStore(replacement, span);
                EmitCheckIterationVersion(plan, span);
                EmitLoad(plan.Source!, span);
                EmitLoad(plan.Index!, span);
                Emit(OpCode.CreateIndexReference, span);
                EmitLoad(replacement, span);
                Emit(OpCode.StoreReferenceDiscard, span);
                EmitTakeIterationVersion(plan, span);
                return;
            }
        }
    }

    /// <summary>Fails with FLET2504 when the source List changed since the step read it.</summary>
    private void EmitCheckIterationVersion(ChainPlan plan, TextSpan span)
    {
        EmitLoad(plan.Source!, span);
        EmitLoad(plan.Version!, span);
        Emit(OpCode.GetIterationCount, span);
        Emit(OpCode.Pop, span);
    }

    /// <summary>After an in-place terminal's own write: the source List's version from now on.</summary>
    private void EmitTakeIterationVersion(ChainPlan plan, TextSpan span)
    {
        EmitLoad(plan.Source!, span);
        Emit(OpCode.GetIterationVersion, span);
        EmitStore(plan.Version!, span);
    }

    /// <summary>
    /// Pushes a chain function's result for one step. An inline lambda's parameters are bound to the step's locals
    /// (or to fresh copies when its body assigns them) and its body is compiled in place; a function value is called.
    /// </summary>
    private void EmitApplyChainFunction(ChainFunction function, VariableSymbol[] arguments, string[] types,
        string? resultType = null, ChainPlan? referencePlan = null)
    {
        if (function.Inline is not { } lambda)
        {
            EmitLoad(function.Value!, function.Argument.Span);
            foreach (VariableSymbol argument in arguments)
                EmitLoad(argument, function.Argument.Span);
            _instructions.Add(new Instruction(OpCode.CallValue, 0, arguments.Length, function.Argument.Span,
                _currentModule.Source.SourceIndex));
            // A called value answers Any to the typed tiers; its declared result is checked as `T r = f(x)` checks it.
            if (resultType is not null && resultType != FletTypeFacts.Any)
                EmitTypeCheck(resultType, function.Argument.Span);
            return;
        }

        ExpressionSyntax? body = function.InlineBody;
        Dictionary<string, VariableSymbol> scope = new(StringComparer.Ordinal);
        for (int index = 0; index < lambda.Parameters.Count; index++)
        {
            ParameterSyntax parameter = lambda.Parameters[index];
            string name = parameter.Identifier.Text;
            if (parameter.IsReference && referencePlan is not null)
            {
                // `ref s ->`: s is the step's own copy of the element, written back once the body is done, as a C#
                // binding's ref cell is; the body therefore never holds a reference into the List.
                scope[name] = arguments[index] with { TypeName = types[index], InferredTypeName = types[index] };
                continue;
            }
            string type = parameter.Type is null ? types[index] : ResolveVisibleTypeName(_currentModule, parameter.Type.Name);
            bool needsCheck = parameter.Type is not null && type != types[index] && type != FletTypeFacts.Any;
            if (!needsCheck && !(body is not null && IsAssignedIn(body, name)) &&
                !function.Prefix.Any(statement => IsAssignedIn(statement, name)))
            {
                scope[name] = arguments[index] with { TypeName = type, InferredTypeName = type };
                continue;
            }
            VariableSymbol copy = AllocateTemporary("chain-parameter", type);
            EmitLoad(arguments[index], parameter.Span);
            if (needsCheck)
                EmitTypeCheck(type, parameter.Span);
            ReserveFreshLoopCell(copy, parameter.Span, includeGlobal: true);
            EmitStore(copy, parameter.Span);
            scope[name] = copy with { TypeName = type };
        }

        _scopes.Add(scope);
        _deferredScopes.Add([]);
        string? declared = lambda.ReturnType is null ? null : ResolveVisibleTypeName(_currentModule, lambda.ReturnType.Name);
        foreach (StatementSyntax statement in function.Prefix)
            CompileStatement(statement);
        if (body is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), lambda.Span);
        }
        else
        {
            CompileExpression(body, declared);
        }
        if (declared is not null && body is not null)
        {
            ValidateTypeCompatibility(InferExpressionType(body), declared, "return value", "lambda", body.Span);
            EmitTypeCheck(declared, body.Span);
        }
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
    }

    private static bool IsAssignedIn(SyntaxNode body, string name) =>
        body.DescendantsAndSelf().Any(node => node switch
        {
            AssignmentExpressionSyntax assignment => assignment.IdentifierToken.Text == name,
            ReferenceExpressionSyntax { Target: NameExpressionSyntax target } => target.IdentifierToken.Text == name,
            _ => false
        });

    private void EmitEmptyCollected(string collectionType, TextSpan span)
    {
        if (FletTypeFacts.IsMapType(collectionType))
        {
            Emit(OpCode.CreateMap, 0, span);
            return;
        }
        if (FletTypeFacts.IsListType(collectionType))
        {
            Emit(OpCode.CreateList, 0, span);
            TagCreatedListForm(EncodeRuntimeTypeName(_currentModule, collectionType));
            return;
        }
        TryEmitEmptyElementCollection(collectionType, span);
    }

    /// <summary>With the collection, then its value(s), on the stack: <c>add(value)</c>, or <c>set(key, value)</c>.</summary>
    private void EmitCollectedAdd(string collectionType, int values, TextSpan span) =>
        EmitCollectionMethod(collectionType, values == 2 ? "set" : "add", values, span);

    private void EmitListMethod(string member, int arguments, TextSpan span) =>
        EmitCollectionMethod(FletTypeFacts.List, member, arguments, span);

    /// <summary>With the collection, then <paramref name="values"/> arguments, on the stack: calls its member.</summary>
    private void EmitCollectionMethod(string collectionType, string member, int values, TextSpan span)
    {
        string receiverType = FletTypeFacts.GetRuntimeTypeName(collectionType);
        if (_host.TryResolveMember(receiverType, member, out NativeMemberDescriptor? descriptor) && descriptor is not null &&
            _host.TryResolveFunction($"{descriptor.ModuleName}.${receiverType}.{member}", out NativeFunctionDescriptor? flat) &&
            flat is not null && values + 1 >= flat.MinimumArguments && values + 1 <= flat.MaximumArguments)
        {
            _instructions.Add(new Instruction(OpCode.CallNative, flat.Id, values + 1, span,
                _currentModule.Source.SourceIndex));
            return;
        }
        _instructions.Add(new Instruction(OpCode.CallNativeMethod, AddConstant(FletValue.FromString(member)), values,
            span, _currentModule.Source.SourceIndex));
    }
}
