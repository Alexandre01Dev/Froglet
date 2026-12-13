using System.Text;
using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.Platforms;

/// <summary>
/// What one source file says of platforms (FROGLET_SPEC.md §15.4.5, §15.4.6): its declaration groups — the
/// declarations of one name and kind at module scope, with or without <c>@platform</c> — and its <c>when platform</c>
/// constructs. It is analysed once per compilation; <see cref="SelectFor"/> then gives the program of one platform.
/// </summary>
/// <remarks>
/// <para>
/// Selection keeps the file's text and its positions: what a platform's program does not contain is overwritten with
/// blanks (and, where it spans lines, a block comment holding the line breaks), so the platform's text has the same
/// length and lines as the file. Everything after selection — lowering, name resolution, type checking, every backend
/// — sees an ordinary Froglet file, and a diagnostic in the kept code points at the same line and column of the file
/// the user wrote.
/// </para>
/// <para>
/// Diagnostics that span platforms (a missing implementation, an overlap, a signature that differs) are found here
/// once, for every targeted platform, so that a project is checked for Linux on a Windows machine.
/// </para>
/// </remarks>
internal sealed class FletPlatformFile
{
    private readonly SourceText _text;
    private FletPlatformSet _targeted;
    // The pairs the file's 'target' and 'platform' header lines leave it in (§15.4.16): every pair without one.
    private FletPlatformSet _headerSet = FletPlatformSet.All;
    private readonly List<(string Name, TextPosition Position)> _declarations = [];
    private readonly List<Group> _groups = [];
    private readonly List<Member> _types = [];
    private readonly List<IWhenPlatformSyntax> _whens = [];
    private readonly Dictionary<IWhenPlatformSyntax, FletPlatformSet> _whenContexts = new(ReferenceEqualityComparer.Instance);
    private readonly List<TextSpan> _alwaysBlank = [];

    private FletPlatformFile(SourceText text, FletPlatformSet targeted)
    {
        _text = text;
        _targeted = targeted;
    }

    /// <summary>The file's text.</summary>
    public SourceText Text => _text;

    /// <summary>The value-form <c>when platform</c> constructs, whose arms must share one type (FLET1299).</summary>
    public IEnumerable<IWhenPlatformSyntax> ValueWhens => _whens.Where(when => when.IsValue);

    /// <summary>
    /// The targets a file's <c>target</c> header names (FROGLET_SPEC.md §15.4.16), as written: <c>["jvm"]</c> for
    /// <c>target jvm</c>; null without the line. A foreign import checks it (Java only in a <c>target jvm</c> file).
    /// </summary>
    public static IReadOnlyList<string>? FileTargets(SyntaxTree tree) =>
        tree.Root.SelectionHeaders.FirstOrDefault(header => header.IsTarget) is { } header
            ? header.Names.Select(name => name.Text).ToArray()
            : null;

    /// <summary>The platforms a file's <c>platform</c> header names, as written; null without the line.</summary>
    public static IReadOnlyList<string>? FilePlatforms(SyntaxTree tree) =>
        tree.Root.SelectionHeaders.FirstOrDefault(header => !header.IsTarget) is { } header
            ? header.Names.Select(name => name.Text).ToArray()
            : null;

    /// <summary>
    /// Whether the text may hold a construct of §15.4 at all: a cheap test that keeps files without one on the path
    /// they always took.
    /// </summary>
    public static bool MayHaveConstructs(string text) =>
        text.Contains("@platform", StringComparison.Ordinal) ||
        text.Contains("@target", StringComparison.Ordinal) ||
        text.Contains("abstract", StringComparison.Ordinal) ||
        (text.Contains("when", StringComparison.Ordinal) &&
         (text.Contains("platform", StringComparison.Ordinal) || text.Contains("target", StringComparison.Ordinal))) ||
        HeaderStart.IsMatch(text);

    // A 'target' or 'platform' header line (§15.4.16) after the file's opening comments and blank lines.
    private static readonly Regex HeaderStart = new(
        @"\A(?:\s|//[^\n]*\n|/\*(?:[^*]|\*(?!/))*\*/|strict\s*;)*(?:target|platform)[ \t]+[A-Za-z_]",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Analyses <paramref name="tree"/>, the file parsed with its own syntaxes, against the targeted platforms, and
    /// reports what holds across platforms to <paramref name="diagnostics"/>.
    /// </summary>
    public static FletPlatformFile Analyze(SyntaxTree tree, FletPlatformSet targeted, FletPlatformDiagnostics diagnostics)
    {
        FletPlatformFile file = new(tree.Text, targeted);
        file.ReadHeaders(tree.Root.SelectionHeaders, diagnostics);
        file.CollectModuleScope(tree.Root.Statements, diagnostics);
        file.CollectNested(tree.Root, diagnostics, atModuleScope: true, targeted);
        file.CheckGroups(diagnostics);
        file.CheckWhens(diagnostics);
        return file;
    }

    /// <summary>
    /// The program of <paramref name="platform"/>: the file's text with every declaration, annotation and arm that is
    /// not in it overwritten (same length, same lines), and what the selection removed.
    /// </summary>
    public FletPlatformFileSelection SelectFor(string platform)
    {
        List<TextSpan> blanks = [.. _alwaysBlank];
        List<FletRemovedDeclaration> removed = [];
        HashSet<string> missing = new(StringComparer.Ordinal);
        Dictionary<int, int> chosenArms = [];

        // A file whose header leaves out this pair is not in its program (§15.4.16): every declaration is gone, so a
        // use of one from a file that is is FLET4123, naming where it is.
        if (!_headerSet.Contains(platform))
        {
            foreach ((string name, TextPosition position) in _declarations)
                removed.Add(new FletRemovedDeclaration(name, _targeted, position, _text.FilePath));
            return new FletPlatformFileSelection(
                SourceText.WithLinesOf(Blank(_text.ToString(), [new TextSpan(0, _text.Length)]), _text.FilePath, _text),
                removed,
                missing,
                chosenArms);
        }

        foreach (Group group in _groups)
        {
            Member? chosen = Choose(group, platform, out _);
            if (chosen is null && group.Base is { IsAbstract: true } && !group.Base.HasBody)
                missing.Add(group.Name);
            foreach (Member member in group.Members)
            {
                if (ReferenceEquals(member, chosen))
                {
                    blanks.AddRange(member.Annotations.Where(annotation => annotation.IsSelection).Select(a => a.Span));
                    if (member.AbstractKeyword is { } keyword)
                        blanks.Add(keyword.Span);
                    continue;
                }
                blanks.Add(member.Region);
            }
            if (chosen is null && !missing.Contains(group.Name))
                removed.Add(new FletRemovedDeclaration(group.Name, group.Availability(_targeted), group.Members[0].NamePosition(_text), _text.FilePath));
        }

        foreach (Member type in _types)
        {
            if (type.Covers.IsEmpty || type.Covers.Contains(platform))
            {
                blanks.AddRange(type.Annotations.Where(annotation => annotation.IsSelection).Select(a => a.Span));
                continue;
            }
            blanks.Add(type.Region);
            removed.Add(new FletRemovedDeclaration(type.Name, type.Covers.Intersect(_targeted), type.NamePosition(_text), _text.FilePath));
        }

        // Each construct inside a region already removed is gone with it; the others keep the arm covering the
        // platform.
        foreach (IWhenPlatformSyntax when in _whens)
        {
            if (blanks.Any(blank => Contains(blank, when.Span)))
                continue;
            WhenPlatformArmSyntax? arm = ArmFor(when, platform);
            if (arm is null && when.IsValue && when.Arms.Count > 0)
                arm = when.Arms[0]; // FLET4140 is reported; a stand-in keeps the rest of the program checkable.
            if (arm is null)
            {
                blanks.Add(when.Span);
                continue;
            }
            chosenArms[when.Span.Start] = IndexOf(when.Arms, arm);
            blanks.Add(TextSpan.FromBounds(when.Span.Start, arm.Result.Span.Start));
            blanks.Add(TextSpan.FromBounds(arm.Result.Span.End, when.Span.End));
        }

        if (blanks.Count == 0)
            return new FletPlatformFileSelection(_text, removed, missing, chosenArms);
        return new FletPlatformFileSelection(
            SourceText.WithLinesOf(Blank(_text.ToString(), blanks), _text.FilePath, _text),
            removed,
            missing,
            chosenArms);
    }

    // ---- Collection --------------------------------------------------------------------------------------------

    /// <summary>
    /// The file's <c>target</c> and <c>platform</c> lines (§15.4.16): the pairs they leave the file in narrow what it
    /// is checked for, and the lines themselves are in no program.
    /// </summary>
    private void ReadHeaders(IReadOnlyList<FileSelectionHeader> headers, FletPlatformDiagnostics diagnostics)
    {
        bool sawTarget = false, sawPlatform = false;
        foreach (FileSelectionHeader header in headers)
        {
            _alwaysBlank.Add(header.Span);
            if (header.IsTarget ? sawTarget : sawPlatform)
            {
                diagnostics.Report("FLET4131", $"A file has one '{header.Keyword.Text}' line: list every name in the first one.",
                    _text, header.Keyword.Span);
                continue;
            }
            if (header.IsTarget)
                sawTarget = true;
            else
                sawPlatform = true;
            FletPlatformSet set = FletPlatformSet.Empty;
            bool allKnown = true;
            foreach (SyntaxToken name in header.Names)
            {
                bool known = header.IsTarget ? FletPlatforms.IsTargetName(name.Text) : FletPlatforms.IsName(name.Text);
                if (!known)
                {
                    allKnown = false;
                    diagnostics.Report("FLET4101",
                        header.IsTarget ? FletPlatforms.UnknownTargetMessage(name.Text) : FletPlatforms.UnknownNameMessage(name.Text),
                        _text, name.Span);
                    continue;
                }
                set = set.Union(header.IsTarget ? FletPlatforms.ExpandTarget(name.Text) : FletPlatforms.Expand(name.Text));
            }
            if (allKnown)
                _headerSet = _headerSet.Intersect(set);
        }
        if (headers.Count > 0 && _headerSet.Intersect(_targeted).IsEmpty)
        {
            diagnostics.ReportWarning("FLET4110",
                $"This file is for {Describe(_headerSet)}, which the project does not target ('targets' and 'platforms' " +
                "lines): it is not checked and not compiled.",
                _text, headers[0].Keyword.Span);
        }
        _targeted = _targeted.Intersect(_headerSet);
    }

    private void CollectModuleScope(IReadOnlyList<StatementSyntax> statements, FletPlatformDiagnostics diagnostics)
    {
        List<Annotation> pending = [];
        Dictionary<(string Kind, string Name), Group> groups = [];
        foreach (StatementSyntax statement in statements)
        {
            if (statement is AnnotationStatementSyntax annotationStatement)
            {
                pending.Add(new Annotation(annotationStatement, _text));
                continue;
            }

            Annotation[] annotations = [.. pending];
            pending.Clear();
            Annotation[] platformAnnotations = annotations.Where(annotation => annotation.IsSelection).ToArray();
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            string? kind = KindOf(declaration);
            if (NameOf(declaration) is { } declared)
                _declarations.Add((declared.Text, _text.GetPosition(declared.Span.Start)));
            FunctionDeclarationSyntax? function = declaration as FunctionDeclarationSyntax;
            bool moduleAbstract = function is { AbstractKeyword: not null };

            if (platformAnnotations.Length == 0 && !moduleAbstract)
            {
                if (kind is "function" or "variable")
                    AddToGroup(groups, new Member(statement, declaration, annotations, kind, _text, _targeted));
                continue;
            }

            if (kind is null)
            {
                foreach (Annotation annotation in platformAnnotations)
                {
                    diagnostics.Report("FLET4126",
                        $"'@{annotation.Word}' goes before a function, an extern, a variable or a type at module scope.",
                        _text, annotation.AtSpan);
                    _alwaysBlank.Add(annotation.Span);
                }
                continue;
            }

            foreach (Annotation[] same in new[] { platformAnnotations.Where(a => a.IsPlatform).ToArray(),
                         platformAnnotations.Where(a => a.IsTarget).ToArray() })
            {
                for (int index = 1; index < same.Length; index++)
                {
                    diagnostics.Report("FLET4126",
                        $"A declaration has one '@{same[index].Word}': list every name in it.",
                        _text, same[index].AtSpan);
                    _alwaysBlank.Add(same[index].Span);
                }
            }

            Member member = new(statement, declaration, annotations, kind, _text, _targeted);
            if (member.IsVariant)
                _memberContexts[statement] = member.Covers;
            foreach (SyntaxToken name in member.PlatformNames)
            {
                if (!FletPlatforms.IsName(name.Text))
                    diagnostics.Report("FLET4101", FletPlatforms.UnknownNameMessage(name.Text), _text, name.Span);
            }
            foreach (SyntaxToken name in member.TargetNames)
            {
                if (!FletPlatforms.IsTargetName(name.Text))
                    diagnostics.Report("FLET4101", FletPlatforms.UnknownTargetMessage(name.Text), _text, name.Span);
            }
            CheckWiderThanHeader(member, diagnostics);

            if (member.IsVariant && member.Covers.Intersect(_targeted).IsEmpty && member.NamesAreKnown)
            {
                diagnostics.ReportWarning("FLET4110",
                    $"This declaration is for {Describe(member.Covers)}, which the project does not target " +
                    "('targets' and 'platforms' lines): it is not checked and not compiled.",
                    _text, member.VariantAt);
            }

            if (kind == "type")
            {
                if (moduleAbstract)
                    continue;
                _types.Add(member);
                continue;
            }

            if (moduleAbstract)
            {
                if (member.IsVariant)
                {
                    diagnostics.Report("FLET4127",
                        "Only the base of a group is abstract: a variant with '@platform' or '@target' implements it, with a body.",
                        _text, function!.AbstractKeyword!.Span);
                }
                else if (function!.Body is not null)
                {
                    diagnostics.Report("FLET4127",
                        $"'abstract fun {function.Identifier.Text}' at module scope declares the contract its " +
                        "'@platform' and '@target' variants implement: it has no body. Remove 'abstract' to give a default.",
                        _text, function.AbstractKeyword!.Span);
                }
            }
            AddToGroup(groups, member);
        }

        foreach (Annotation orphan in pending.Where(annotation => annotation.IsSelection))
        {
            diagnostics.Report("FLET4126",
                $"'@{orphan.Word}' goes before a function, an extern, a variable or a type at module scope.",
                _text, orphan.AtSpan);
            _alwaysBlank.Add(orphan.Span);
        }

        foreach (Group group in groups.Values.Where(group => group.HasPlatformMembers))
            _groups.AddRange(SplitOverloads(group, diagnostics));
    }

    /// <summary>
    /// An overload set (several bases of one name, §10) is one group per overload: each variant joins the base with its
    /// parameter types, and a variant that matches none is FLET4125 and is in no program.
    /// </summary>
    private IEnumerable<Group> SplitOverloads(Group group, FletPlatformDiagnostics diagnostics)
    {
        Member[] bases = group.Members.Where(member => !member.IsVariant).ToArray();
        if (group.Kind != "function" || bases.Length < 2)
        {
            yield return group;
            yield break;
        }

        Dictionary<string, Group> byTypes = new(StringComparer.Ordinal);
        foreach (Member baseMember in bases)
        {
            if (!byTypes.TryGetValue(baseMember.ParameterTypes, out Group? overload))
            {
                overload = new Group(group.Kind, group.Name);
                byTypes.Add(baseMember.ParameterTypes, overload);
            }
            overload.Members.Add(baseMember);
        }
        foreach (Member variant in group.Members.Where(member => member.IsVariant))
        {
            if (byTypes.TryGetValue(variant.ParameterTypes, out Group? overload))
            {
                overload.Members.Add(variant);
                continue;
            }
            diagnostics.Report("FLET4125",
                $"This variant of '{group.Name}' matches none of its overloads by parameter types " +
                $"({string.Join("; ", bases.Select(candidate => "(" + candidate.ParameterTypes + ")"))}).",
                _text, variant.NameSpan);
            _alwaysBlank.Add(variant.Region);
        }
        foreach (Group overload in byTypes.Values.Where(overload => overload.HasPlatformMembers))
            yield return overload;
    }

    private static void AddToGroup(Dictionary<(string Kind, string Name), Group> groups, Member member)
    {
        (string, string) key = (member.Kind, member.Name);
        if (!groups.TryGetValue(key, out Group? group))
        {
            group = new Group(member.Kind, member.Name);
            groups.Add(key, group);
        }
        group.Members.Add(member);
    }

    /// <summary>
    /// FLET4129 (§15.4.16): a <c>@target</c> naming a target the file's <c>target</c> line leaves out, so the declaration
    /// would widen its file.
    /// </summary>
    private void CheckWiderThanHeader(Member member, FletPlatformDiagnostics diagnostics)
    {
        if (member.TargetAnnotation is not { } target || !member.NamesAreKnown)
            return;
        FletPlatformSet headerTargets = HeaderTargets();
        if (!headerTargets.ContainsAll(FletPlatforms.ExpandTargets(member.TargetNames.Select(name => name.Text))))
        {
            diagnostics.Report("FLET4129",
                "This '@target' names a target the file's 'target' line leaves out: a declaration narrows its file, never widens it.",
                _text, target.AtSpan);
        }
    }

    // The pairs of the targets the file's header keeps, on every platform (every target without a header).
    private FletPlatformSet HeaderTargets()
    {
        FletPlatformSet set = FletPlatformSet.Empty;
        foreach (string target in FletPlatforms.Targets)
        {
            FletPlatformSet pairs = FletPlatforms.ExpandTarget(target);
            if (pairs.Overlaps(_headerSet))
                set = set.Union(pairs);
        }
        return set;
    }

    /// <summary>
    /// Finds <c>@platform</c> where it cannot be, and every <c>when platform</c>, anywhere in the file, each with the
    /// targeted platforms whose programs reach it: inside a variant or an arm, only the platforms they cover.
    /// </summary>
    private void CollectNested(SyntaxNode node, FletPlatformDiagnostics diagnostics, bool atModuleScope, FletPlatformSet context)
    {
        foreach (SyntaxNode child in node.GetChildren())
        {
            FletPlatformSet childContext = context;
            if (atModuleScope && _memberContexts.TryGetValue(child, out FletPlatformSet covered))
                childContext = context.Intersect(covered);
            if (child is AnnotationStatementSyntax { QualifiedName: "platform" or "target" } annotation && !atModuleScope)
            {
                diagnostics.Report("FLET4126",
                    $"'@{annotation.QualifiedName}' goes before a declaration at module scope, not inside a class, a " +
                    $"function or a block: use 'when {annotation.QualifiedName}' there.",
                    _text, annotation.AtToken.Span);
                _alwaysBlank.Add(annotation.Span);
            }
            if (child is IWhenPlatformSyntax when)
            {
                _whens.Add(when);
                _whenContexts[when] = childContext;
                FletPlatformSet named = FletPlatformSet.Empty;
                foreach (WhenPlatformArmSyntax arm in when.Arms.Where(arm => arm.Wildcard is null))
                    named = named.Union(ArmNames(when, arm));
                foreach (WhenPlatformArmSyntax arm in when.Arms)
                {
                    FletPlatformSet armSet = arm.Wildcard is not null
                        ? FletPlatformSet.All.Except(named)
                        : ArmNames(when, arm);
                    CollectNested(arm, diagnostics, atModuleScope: false, childContext.Intersect(armSet));
                }
                continue;
            }
            CollectNested(child, diagnostics, atModuleScope: false, childContext);
        }
    }

    // The platforms each module-scope declaration with '@platform' covers: what the constructs inside it may reach.
    private readonly Dictionary<SyntaxNode, FletPlatformSet> _memberContexts = new(ReferenceEqualityComparer.Instance);

    // ---- Groups ------------------------------------------------------------------------------------------------

    private void CheckGroups(FletPlatformDiagnostics diagnostics)
    {
        foreach (Group group in _groups)
        {
            CheckSignatures(group, diagnostics);

            Dictionary<string, FletPlatformSet> missing = [];
            Dictionary<(Member, Member), FletPlatformSet> overlaps = [];
            Dictionary<(Member, Member), FletPlatformSet> ambiguities = [];
            foreach (string platform in _targeted.Names)
            {
                Member? chosen = Choose(group, platform, out Member? rival, out Member? ambiguous);
                if (rival is not null && chosen is not null)
                {
                    (Member, Member) pair = chosen.Start < rival.Start ? (chosen, rival) : (rival, chosen);
                    overlaps[pair] = overlaps.GetValueOrDefault(pair).Union(FletPlatformSet.Of(platform));
                }
                if (ambiguous is not null && chosen is not null)
                {
                    (Member, Member) pair = chosen.Start < ambiguous.Start ? (chosen, ambiguous) : (ambiguous, chosen);
                    ambiguities[pair] = ambiguities.GetValueOrDefault(pair).Union(FletPlatformSet.Of(platform));
                }
                if (chosen is null && group.Base is { IsAbstract: true, HasBody: false })
                    missing[group.Name] = missing.GetValueOrDefault(group.Name).Union(FletPlatformSet.Of(platform));
            }

            foreach (((Member first, Member later), FletPlatformSet platforms) in overlaps)
            {
                diagnostics.Report("FLET4124",
                    $"'{group.Name}' has two variants for {platforms} at the same level: the one at line " +
                    $"{first.NamePosition(_text).Line} and this one. Name the platform in one of them only.",
                    _text, later.VariantAt, platforms);
            }

            foreach (((Member first, Member later), FletPlatformSet platforms) in ambiguities)
            {
                diagnostics.Report("FLET4128",
                    $"'{group.Name}' has two variants for {platforms} and neither is more precise: {first.AnnotationText} " +
                    $"at line {first.NamePosition(_text).Line} and {later.AnnotationText} here. Add a variant for " +
                    $"{platforms} itself, or name it in only one of them.",
                    _text, later.VariantAt, platforms);
            }

            foreach ((string name, FletPlatformSet platforms) in missing)
            {
                Member abstractBase = group.Base!;
                diagnostics.Report("FLET4122",
                    $"'{name}' has no implementation for {platforms}: add a variant '{VariantFor(platforms)}', " +
                    $"a per-platform file, or remove {platforms} from the 'targets' or 'platforms' line.",
                    _text, abstractBase.NameSpan, platforms);
            }
        }
    }

    private void CheckSignatures(Group group, FletPlatformDiagnostics diagnostics)
    {
        // After SplitOverloads a group has at most one base; without one, its first variant is the reference.
        Member reference = group.Base ?? group.Members.First(member => member.IsVariant);
        foreach (Member variant in group.Members.Where(member => member.IsVariant))
        {

            if (ReferenceEquals(reference, variant) || reference.Signature == variant.Signature)
                continue;
            string what = group.Kind == "variable" ? "declared type" : "signature";
            diagnostics.Report("FLET4125",
                $"A variant has its group's {what} exactly: '{group.Name}' is '{reference.Signature}' at line " +
                $"{reference.NamePosition(_text).Line}, and '{variant.Signature}' here.",
                _text, variant.NameSpan);
        }
    }

    /// <summary>
    /// The declaration of <paramref name="group"/> in the program of <paramref name="platform"/>: the variant covering it
    /// at the highest level, else the base when it has a body, else none. <paramref name="rival"/> is another
    /// variant covering it at the same level (FLET4124).
    /// </summary>
    private static Member? Choose(Group group, string platform, out Member? rival) =>
        Choose(group, platform, out rival, out _);

    /// <summary>
    /// The declaration of <paramref name="group"/> in the program of <paramref name="platform"/>: the most precise
    /// variant covering it (§15.4.5: a variant for ios beats one for apple, which beats one for unix), else the base
    /// when it has a body, else none. <paramref name="rival"/> is another variant exactly as precise (FLET4124);
    /// <paramref name="ambiguous"/> one whose platforms are neither part of the chosen one's nor contain them
    /// (FLET4128: apple and mobile on ios). Either way the first variant stands in, so the rest stays checkable.
    /// </summary>
    private static Member? Choose(Group group, string platform, out Member? rival, out Member? ambiguous)
    {
        rival = null;
        ambiguous = null;
        IReadOnlyList<Member> best = FletPlatforms.MostPrecise(
            group.Members.Where(member => member.IsVariant),
            member => member.CoverSet(platform));
        if (best.Count > 0)
        {
            Member chosen = best[0];
            FletPlatformSet chosenSet = SetOf(chosen, platform);
            foreach (Member other in best.Skip(1))
            {
                if (SetOf(other, platform) == chosenSet)
                    rival ??= other;
                else
                    ambiguous ??= other;
            }
            return chosen;
        }
        return group.Base is { } baseMember && (!baseMember.IsAbstract || baseMember.HasBody) ? baseMember : null;
    }

    private static FletPlatformSet SetOf(Member member, string platform) => member.CoverSet(platform);

    /// <summary>
    /// The annotations of a variant for <paramref name="pairs"/>, for a FLET4122 fix: <c>@target(jvm)</c> when they are
    /// one target's targeted pairs, <c>@platform(linux)</c> when they are native or web pairs, else both.
    /// </summary>
    private string VariantFor(FletPlatformSet pairs)
    {
        string[] targets = pairs.Names.Select(FletPlatforms.TargetOfSlot).Distinct(StringComparer.Ordinal).ToArray();
        string[] platforms = pairs.Names.Select(FletPlatforms.PlatformOfSlot).Distinct(StringComparer.Ordinal).ToArray();
        if (targets.Length == 1 && targets[0] != FletPlatforms.Native && targets[0] != FletPlatforms.Web &&
            FletPlatforms.ExpandTarget(targets[0]).Intersect(_targeted) == pairs)
            return $"@target({targets[0]})";
        if (targets.All(target => target is FletPlatforms.Native or FletPlatforms.Web))
            return $"@platform({string.Join(", ", platforms)})";
        return $"@target({string.Join(", ", targets)}) @platform({string.Join(", ", platforms)})";
    }

    /// <summary>The pairs a <c>when</c> arm's names stand for: targets for <c>when target</c>, else platforms.</summary>
    private static FletPlatformSet ArmNames(IWhenPlatformSyntax when, WhenPlatformArmSyntax arm) =>
        when.IsTarget
            ? FletPlatforms.ExpandTargets(arm.Names.Select(name => name.Text))
            : FletPlatforms.Expand(arm.Names.Select(name => name.Text));

    private static bool IsArmName(IWhenPlatformSyntax when, string name) =>
        when.IsTarget ? FletPlatforms.IsTargetName(name) : FletPlatforms.IsName(name);

    // ---- when platform -----------------------------------------------------------------------------------------

    private void CheckWhens(FletPlatformDiagnostics diagnostics)
    {
        foreach (IWhenPlatformSyntax when in _whens)
        {
            // The platforms whose programs reach this construct: the targeted ones, narrowed by an enclosing variant
            // or arm. A construct no program reaches is not checked, as the code around it is not.
            FletPlatformSet reached = _whenContexts.GetValueOrDefault(when, _targeted);
            FletPlatformSet named = FletPlatformSet.Empty;
            foreach (WhenPlatformArmSyntax arm in when.Arms)
            {
                if (arm.Wildcard is not null)
                    continue;
                FletPlatformSet armSet = FletPlatformSet.Empty;
                foreach (SyntaxToken name in arm.Names)
                {
                    if (!IsArmName(when, name.Text))
                    {
                        diagnostics.Report("FLET4101",
                            when.IsTarget ? FletPlatforms.UnknownTargetMessage(name.Text) : FletPlatforms.UnknownNameMessage(name.Text),
                            _text, name.Span);
                        continue;
                    }
                    FletPlatformSet set = when.IsTarget ? FletPlatforms.ExpandTarget(name.Text) : FletPlatforms.Expand(name.Text);
                    FletPlatformSet twice = set.Intersect(named).Intersect(reached);
                    if (!twice.IsEmpty)
                    {
                        diagnostics.Report("FLET4141",
                            $"{twice} is already covered by an earlier arm: the arms of 'when {when.PlatformToken.Text}' do not overlap.",
                            _text, name.Span, twice);
                    }
                    armSet = armSet.Union(set);
                    named = named.Union(set);
                }
                if (!reached.IsEmpty && armSet.Intersect(_targeted).IsEmpty &&
                    arm.Names.All(name => IsArmName(when, name.Text)))
                {
                    diagnostics.ReportWarning("FLET4110",
                        $"This arm is for {Describe(armSet)}, which the project does not target ('targets' and 'platforms' " +
                        "lines): it is not checked and not compiled.",
                        _text, arm.Names[0].Span);
                }
            }

            FletPlatformSet uncovered = reached.Except(named);
            WhenPlatformArmSyntax? wildcard = when.Arms.FirstOrDefault(arm => arm.Wildcard is not null);
            if (wildcard is not null)
            {
                if (uncovered.IsEmpty && !reached.IsEmpty)
                {
                    diagnostics.ReportWarning("FLET4142",
                        "'_' covers no targeted platform: every one has an arm of its own.",
                        _text, wildcard.Wildcard!.Span);
                }
            }
            else if (!uncovered.IsEmpty)
            {
                diagnostics.Report("FLET4140",
                    $"'when {when.PlatformToken.Text}' has no arm for {uncovered}: add one, or '_'.",
                    _text, when.WhenToken.Span, uncovered);
            }
        }
    }

    /// <summary>The arm of <paramref name="when"/> covering <paramref name="platform"/>: the one naming it, else <c>_</c>.</summary>
    internal static WhenPlatformArmSyntax? ArmFor(IWhenPlatformSyntax when, string platform)
    {
        foreach (WhenPlatformArmSyntax arm in when.Arms)
        {
            if (arm.Names.Any(name => when.IsTarget
                    ? FletPlatforms.ExpandTarget(name.Text).Contains(platform)
                    : FletPlatforms.Covers(name.Text, platform)))
                return arm;
        }
        return when.Arms.FirstOrDefault(arm => arm.Wildcard is not null);
    }

    private static int IndexOf(IReadOnlyList<WhenPlatformArmSyntax> arms, WhenPlatformArmSyntax arm)
    {
        for (int index = 0; index < arms.Count; index++)
        {
            if (ReferenceEquals(arms[index], arm))
                return index;
        }
        return -1;
    }

    // ---- Blanking ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Overwrites <paramref name="regions"/> of <paramref name="text"/> with blanks. A region that spans lines becomes a
    /// block comment holding its line breaks, so that they end no statement; when the comment cannot hold them all —
    /// a region that starts or ends with a line break, as after a value's last arm — its line breaks become blanks too.
    /// The result has the length of <paramref name="text"/>; <see cref="SourceText.WithLinesOf"/> keeps its lines.
    /// </summary>
    internal static string Blank(string text, IEnumerable<TextSpan> regions)
    {
        char[] characters = text.ToCharArray();
        foreach (TextSpan region in Merge(regions))
        {
            int start = Math.Clamp(region.Start, 0, characters.Length);
            int end = Math.Clamp(region.End, start, characters.Length);
            bool spansLines = false;
            for (int index = start; index < end; index++)
            {
                if (characters[index] is '\r' or '\n')
                    spansLines = true;
                else
                    characters[index] = ' ';
            }
            if (!spansLines)
                continue;

            int firstBreak = Array.FindIndex(characters, start, end - start, c => c is '\r' or '\n');
            int lastBreak = Array.FindLastIndex(characters, end - 1, end - start, c => c is '\r' or '\n');
            // The opener sits before the first line break, the closer after the last; a '/' just before the region
            // would turn the opener into a line comment, so the opener moves one place right.
            int opener = start;
            if (opener > 0 && characters[opener - 1] == '/')
                opener++;
            int closer = end - 2;
            if (opener + 1 < firstBreak && closer > lastBreak)
            {
                characters[opener] = '/';
                characters[opener + 1] = '*';
                characters[closer] = '*';
                characters[closer + 1] = '/';
                continue;
            }
            for (int index = start; index < end; index++)
                characters[index] = ' ';
        }
        return new string(characters);
    }

    private static IEnumerable<TextSpan> Merge(IEnumerable<TextSpan> regions)
    {
        TextSpan? current = null;
        foreach (TextSpan region in regions.Where(region => region.Length > 0).OrderBy(region => region.Start))
        {
            if (current is { } open && region.Start <= open.End)
            {
                current = TextSpan.FromBounds(open.Start, Math.Max(open.End, region.End));
                continue;
            }
            if (current is { } done)
                yield return done;
            current = region;
        }
        if (current is { } last)
            yield return last;
    }

    private static bool Contains(TextSpan outer, TextSpan inner) => inner.Start >= outer.Start && inner.End <= outer.End;

    private static string Describe(FletPlatformSet set) => set.IsEmpty ? "no platform" : set.ToString();

    // ---- Declarations ------------------------------------------------------------------------------------------

    /// <summary>The kind a declaration's group is made of: function (externs included), variable or type.</summary>
    private static string? KindOf(StatementSyntax declaration) => declaration switch
    {
        FunctionDeclarationSyntax => "function",
        VariableDeclarationSyntax => "variable",
        ClassDeclarationSyntax or InterfaceDeclarationSyntax or RecordDeclarationSyntax or EnumDeclarationSyntax or
            NewtypeDeclarationSyntax => "type",
        _ => null
    };

    internal static SyntaxToken? NameOf(StatementSyntax declaration) => declaration switch
    {
        FunctionDeclarationSyntax function => function.Identifier,
        VariableDeclarationSyntax variable => variable.Identifier,
        ClassDeclarationSyntax type => type.Identifier,
        InterfaceDeclarationSyntax type => type.Identifier,
        RecordDeclarationSyntax type => type.Identifier,
        EnumDeclarationSyntax type => type.Identifier,
        NewtypeDeclarationSyntax type => type.Identifier,
        EventContractDeclarationSyntax eventContract => eventContract.Identifier,
        _ => null
    };

    /// <summary>
    /// A declaration's signature as §15.4.5 compares it — token by token, blanks aside: a function's export, async,
    /// type parameters, parameters (names, types, <c>ref</c>, defaults) and result; a variable's declared type.
    /// </summary>
    internal static string SignatureOf(StatementSyntax statement, SourceText text)
    {
        bool exported = statement is ExportDeclarationSyntax;
        StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
        string prefix = exported ? "export " : string.Empty;
        switch (declaration)
        {
            case FunctionDeclarationSyntax function:
            {
                StringBuilder signature = new(prefix);
                if (function.AsyncKeyword is not null)
                    signature.Append("async ");
                signature.Append("fun ").Append(function.Identifier.Text);
                if (function.TypeParameters is { } typeParameters)
                    signature.Append(Normalize(text.GetText(typeParameters.Span)));
                signature.Append('(').Append(string.Join(", ",
                    function.Parameters.Select(parameter => Normalize(text.GetText(parameter.Span))))).Append(')');
                if (function.ReturnType is { } returnType)
                    signature.Append(": ").Append(Normalize(text.GetText(returnType.Span)));
                return signature.ToString();
            }
            case VariableDeclarationSyntax variable:
                return prefix + variable.Identifier.Text + ": " +
                       (variable.Type is { } type ? Normalize(text.GetText(type.Span)) : "(inferred)");
            default:
                return prefix + declaration.Kind;
        }
    }

    private static readonly Regex Punctuation = new(@"\s*([(),:=<>\[\]?{}.|&])\s*", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Blanks = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static string Normalize(string text) =>
        Blanks.Replace(Punctuation.Replace(text, "$1"), " ").Trim().Replace(",", ", ").Replace(":", ": ");

    /// <summary>A declaration annotation and what it says.</summary>
    private sealed class Annotation(AnnotationStatementSyntax syntax, SourceText text)
    {
        public AnnotationStatementSyntax Syntax { get; } = syntax;
        public bool IsPlatform { get; } = syntax.QualifiedName == "platform";
        public bool IsTarget { get; } = syntax.QualifiedName == "target";
        public bool IsSelection => IsPlatform || IsTarget;
        public string Word => Syntax.QualifiedName;
        public TextSpan Span { get; } = syntax.Span;
        public TextSpan AtSpan { get; } = syntax.AtToken.Span;
        public IReadOnlyList<SyntaxToken> Names { get; } = syntax.Arguments.Select(argument => argument.NameToken).ToArray();
        public SourceText Text { get; } = text;
    }

    /// <summary>One declaration at module scope, with the annotations before it.</summary>
    private sealed class Member
    {
        public Member(
            StatementSyntax statement,
            StatementSyntax declaration,
            IReadOnlyList<Annotation> annotations,
            string kind,
            SourceText text,
            FletPlatformSet targeted)
        {
            Statement = statement;
            Declaration = declaration;
            Annotations = annotations;
            Kind = kind;
            PlatformAnnotation = annotations.FirstOrDefault(annotation => annotation.IsPlatform);
            PlatformNames = PlatformAnnotation?.Names ?? [];
            TargetAnnotation = annotations.FirstOrDefault(annotation => annotation.IsTarget);
            TargetNames = TargetAnnotation?.Names ?? [];
            // Both annotations: the pairs both name (§15.4.16, '@target(native) @platform(android)').
            Covers = !IsVariant
                ? FletPlatformSet.Empty
                : (PlatformAnnotation is null ? FletPlatformSet.All : FletPlatforms.Expand(PlatformNames.Select(n => n.Text)))
                    .Intersect(TargetAnnotation is null ? FletPlatformSet.All : FletPlatforms.ExpandTargets(TargetNames.Select(n => n.Text)));
            SyntaxToken name = NameOf(declaration)!;
            Name = name.Text;
            NameSpan = name.Span;
            FunctionDeclarationSyntax? function = declaration as FunctionDeclarationSyntax;
            AbstractKeyword = function?.AbstractKeyword;
            HasBody = function is null || function.Body is not null || function.ExternKeyword is not null;
            Signature = SignatureOf(statement, text);
            ParameterTypes = function is null
                ? string.Empty
                : string.Join(", ", function.Parameters.Select(parameter =>
                    (parameter.IsReference ? "ref " : string.Empty) +
                    (parameter.Type is { } type ? Normalize(text.GetText(type.Span)) : "?")));
            Start = annotations.Count > 0 ? annotations[0].Span.Start : statement.Span.Start;
            Region = TextSpan.FromBounds(Start, statement.Span.End);
            _ = targeted;
        }

        public StatementSyntax Statement { get; }
        public StatementSyntax Declaration { get; }
        public IReadOnlyList<Annotation> Annotations { get; }
        public string Kind { get; }
        public Annotation? PlatformAnnotation { get; }
        public IReadOnlyList<SyntaxToken> PlatformNames { get; }
        public Annotation? TargetAnnotation { get; }
        public IReadOnlyList<SyntaxToken> TargetNames { get; }
        public FletPlatformSet Covers { get; }

        /// <summary>Whether it carries <c>@platform</c> or <c>@target</c>: a variant of its group, not its base.</summary>
        public bool IsVariant => PlatformAnnotation is not null || TargetAnnotation is not null;

        /// <summary>Whether every name its annotations give is known (FLET4101 reports the others).</summary>
        public bool NamesAreKnown =>
            PlatformNames.All(name => FletPlatforms.IsName(name.Text)) && TargetNames.All(name => FletPlatforms.IsTargetName(name.Text));

        /// <summary>Where a diagnostic about the variant points: the '@' of its first selection annotation.</summary>
        public TextSpan VariantAt => (PlatformAnnotation ?? TargetAnnotation)!.AtSpan;

        /// <summary>Its annotations as written, for a message: <c>@target(jvm) @platform(linux)</c>.</summary>
        public string AnnotationText => string.Join(" ", new[]
        {
            TargetAnnotation is null ? null : $"@target({string.Join(", ", TargetNames.Select(name => name.Text))})",
            PlatformAnnotation is null ? null : $"@platform({string.Join(", ", PlatformNames.Select(name => name.Text))})"
        }.Where(text => text is not null));

        /// <summary>
        /// How precisely the variant covers <paramref name="slot"/>: on each axis it names, the most precise of its names
        /// covering the pair; the pairs both axes keep. Empty when it does not cover the pair.
        /// </summary>
        public FletPlatformSet CoverSet(string slot)
        {
            if (!IsVariant)
                return FletPlatformSet.Empty;
            FletPlatformSet set = FletPlatformSet.All;
            if (PlatformAnnotation is not null)
                set = set.Intersect(FletPlatforms.CoverSet(PlatformNames.Select(name => name.Text), slot));
            if (TargetAnnotation is not null)
                set = set.Intersect(FletPlatforms.TargetCoverSet(TargetNames.Select(name => name.Text), slot));
            return set.Contains(slot) ? set : FletPlatformSet.Empty;
        }
        public string Name { get; }
        public TextSpan NameSpan { get; }
        public SyntaxToken? AbstractKeyword { get; }
        public bool IsAbstract => AbstractKeyword is not null;
        public bool HasBody { get; }
        public string Signature { get; }
        public string ParameterTypes { get; }
        public int Start { get; }

        /// <summary>The text the declaration takes, its annotations included: what a program without it loses.</summary>
        public TextSpan Region { get; }

        public TextPosition NamePosition(SourceText text) => text.GetPosition(NameSpan.Start);
    }

    /// <summary>The declarations of one name and kind in a file, when one of them carries <c>@platform</c> or is abstract.</summary>
    private sealed class Group(string kind, string name)
    {
        public string Kind { get; } = kind;
        public string Name { get; } = name;
        public List<Member> Members { get; } = [];

        public bool HasPlatformMembers => Members.Any(member => member.IsVariant || member.IsAbstract);

        /// <summary>The declaration without <c>@platform</c>, when there is exactly one.</summary>
        public Member? Base
        {
            get
            {
                Member[] bases = Members.Where(member => !member.IsVariant).ToArray();
                return bases.Length == 1 ? bases[0] : null;
            }
        }

        /// <summary>The targeted platforms whose program keeps one declaration of the group.</summary>
        public FletPlatformSet Availability(FletPlatformSet targeted)
        {
            FletPlatformSet available = FletPlatformSet.Empty;
            foreach (string platform in targeted.Names)
            {
                if (Choose(this, platform, out _) is not null)
                    available = available.Union(FletPlatformSet.Of(platform));
            }
            return available;
        }
    }
}

/// <summary>A module-scope declaration the program of a platform does not have, so that a use of it is FLET4123.</summary>
internal sealed record FletRemovedDeclaration(string Name, FletPlatformSet AvailableOn, TextPosition Position, string FilePath);

/// <summary>The program of one platform for one file: its text, and what selection removed from it.</summary>
internal sealed record FletPlatformFileSelection(
    SourceText Text,
    IReadOnlyList<FletRemovedDeclaration> Removed,
    IReadOnlySet<string> MissingImplementations,
    IReadOnlyDictionary<int, int> ChosenArms);
