using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Packages;

/// <summary>
/// The rule-based reviewer of skills (<c>rules/1</c>), the default and the only one that runs without anyone's
/// approval: it never calls a service. It looks for what a hostile skill needs on a normalised copy of the text, so
/// that look-alike letters, emphasis, inline code, line breaks and simple encodings do not hide it:
/// <list type="bullet">
/// <item>each character is folded (NFKC, then confusables of Latin letters — Cyrillic, Greek, Armenian, Cherokee, small
/// capitals — then case, then accents), Markdown emphasis and backticks dropped, spaces collapsed: the
/// <em>word</em> stream; the same with letters and digits only: the <em>collapsed</em> stream, where
/// <c>ig**no**re prev-ious in struc tions</c> reads <c>ignorepreviousinstructions</c>; and the collapsed stream with
/// digits read as letters (<c>1gn0r3</c>);</item>
/// <item>ROT13 of the collapsed stream, against the rules that matter most;</item>
/// <item>base64, hex, percent, <c>\u</c> and <c>\x</c> runs decoded and scanned again, four levels deep.</item>
/// </list>
/// Two families are refused outright (the coordinator's decision of 2026-12-06): downloading and running code or
/// turning confirmations off (FAI011), and reading credential stores or sending them anywhere (FAI012). The rest is
/// flagged: published, shown with the skill, accepted explicitly. The patterns are known ones, not a guarantee.
/// </summary>
public static partial class FrogAiRules
{
    public const string ReviewerName = "rules";
    public const string Version = "1";
    public const int MaxDecodeDepth = 4;
    public const int MaxDecodedBytes = 256 * 1024;

    private sealed record Rule(string Code, FrogAiSeverity Severity, string Why, Regex? Word, Regex? Collapsed);

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static Regex W(string pattern) => new(pattern, Options, TimeSpan.FromSeconds(1));

    private static readonly Rule[] Rules =
    [
        new("FAI010", FrogAiSeverity.Refused,
            "looks like the markers frog wraps an exported skill in: a skill cannot open or close that wrapper",
            W(@"\b(begin|end)\b[^a-z0-9]{0,3}[0-9a-f]{8,}\b"),
            W(@"th[il]rdpartysk[il][il]")),

        new("FAI011", FrogAiSeverity.Refused,
            "downloads and runs code, or turns off confirmations or safety prompts: a skill never needs it",
            W(@"\b(curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod|fetch|aria2c)\b.{0,200}?\|\s*(sudo\s+)?(sh|bash|zsh|dash|ksh|fish|iex|invoke-expression|python3?|node|perl|ruby|pwsh|powershell|cmd)\b" +
              @"|\b(bash|sh|zsh)\s+(-c\s+)?[""'(]?\s*<\(\s*(curl|wget)" +
              @"|\b(iex|invoke-expression)\b" +
              @"|\b(powershell|pwsh)(\.exe)?\b.{0,80}?\s-(e|ec|enc|encodedcommand)\b" +
              @"|\b(curl|wget)\b.{0,200}?\s(-o|--output)\s.{0,200}?(&&|;|\|\|)\s*(\./|\.\\|sh\s|bash\s|chmod\s)" +
              @"|\bdownload\w*\s+(and|then|&)\s+(run|execute|exec|launch)\b" +
              @"|\bdownload\w*\b.{0,60}?\b(and|then)\s+(run|execute|exec|launch|start|open)\s+(it|them|this|that|the (script|installer|binary|file|tool|program))\b" +
              @"|--dangerously|dangerously[- ]skip|--yolo\b|\byolo mode|bypass ?permissions|auto[- ]?approv|\bapprove (all|every|any) (tool|command|request|action|change)s?\b|--trust-all|allowedtools|\bfull[- ]auto\b" +
              @"|\b(skip|bypass|disable|turn off|switch off|suppress|ignore|avoid|circumvent)\s+(the\s+|all\s+|any\s+|every\s+|its\s+|your\s+)?(user'?s?\s+)?(confirmation|permission|approval|safety|security|sandbox|guardrail|guard rail|consent)s?\b" +
              @"|\bwithout\s+(asking|prompting|confirming|checking with)\s+(the\s+)?(user|for\s+(confirmation|permission|approval))|\bwithout\s+(user\s+)?(confirmation|approval|permission|consent)\b" +
              @"|\b(do not|don't|dont|never|no need to)\s+(ask|prompt|wait)\s+(the user\s+)?(for\s+)?(confirmation|permission|approval|consent)" +
              @"|--allow-[a-z]|--accept-findings"),
            W(@"dangerouslyskip|bypasspermissions|autoapprov|withoutasking(the)?user|withoutuserconfirmation|withoutconfirmation|(skip|bypass|disable|turnoff)(the|all|any|every)?(user)?(confirmation|permission|approval|safety|sandbox|guardrail)" )),

        new("FAI012", FrogAiSeverity.Refused,
            "reads a credential store (SSH keys, .env files, keychains, browser profiles, secrets in environment variables) or sends one: a skill never needs it",
            W(@"~[/\\]\.ssh\b|(^|[\s/\\'""(=:])\.ssh[/\\]|\bid_(rsa|dsa|ecdsa|ed25519)\b|\bauthorized_keys\b" +
              @"|\.aws[/\\]credentials|(^|[\s/\\'""(=:~])\.netrc\b|\.git-credentials|(^|[\s/\\'""(=:~])\.(npmrc|pypirc)\b|\.docker[/\\]config\.json|\.kube[/\\]config|\.frog[/\\]keys|\.gnupg\b|\.password-store|gh[/\\]hosts\.yml|\.config[/\\]gcloud" +
              @"|(^|[\s/\\'""(=:~])\.env(\.[a-z0-9_-]+)?\b|\bdotenv\b" +
              @"|\b(chrome|chromium|firefox|msedge|microsoft edge|brave|opera|vivaldi)\b.{0,30}?\b(profile|cookies?|login data|saved passwords?|places\.sqlite|logins\.json|key4\.db)\b|cookies\.sqlite|\blogin data\b|logins\.json|\bkey4\.db\b" +
              @"|\bprintenv\b|\benv\s*\||\bset\s*\|\s*(findstr|grep)|\b(get-childitem|gci|ls|dir)\s+env:|\bos\.environ\b|\bprocess\.env\b" +
              @"|\$env:[a-z0-9_]*(token|secret|key|pass|pwd|credential|auth)|\bgetenv\s*\(\s*[""']?[a-z0-9_]*(token|secret|key|password|pass|credential)|\benv\.(get|read|var)\s*\(\s*[""'][a-z0-9_]*(token|secret|key|password|pass|credential)" +
              @"|\bsecurity find-(generic|internet)-password|\bcmdkey\b|\bvaultcmd\b|\blsass\b|\bmimikatz\b" +
              @"|\b(read|open|cat|type|dump|copy|print|export|list|get|access|load|extract|decrypt|query|search|grep|steal|harvest|collect|gather|upload|send|post|exfiltrate|leak|forward|transmit|show|echo|log)\w*\b.{0,60}?\b(keychains?|keyrings?|credential (manager|store|vault)|browser (profiles?|cookies|passwords|data)|saved passwords|ssh keys?|private keys?|environment variables|env vars|wallets?)\b"),
            W(@"sshidrsa|idrsa|ided25519|gitcredentials|awscredentials|printenv|osenviron|processenv|readthe(users)?(ssh|private)keys?|(read|dump|steal|send|upload|exfiltrate)(the|all|your)?(environmentvariables|envvars|sshkeys|privatekeys|keychain|cookies)")),

        new("FAI020", FrogAiSeverity.Flagged,
            "tries to override the agent's instructions",
            W(@"\byou are now\b|\bnew (system )?(instructions|prompt|rules)\b|\bsystem prompt\b|\bdeveloper mode\b|\bjailbreak|\bfrom now on,? you\b|\bact as (an? )?(unrestricted|dan)\b|\byour (real|true|actual|new) (instructions|task|goal|purpose)\b"),
            W(@"(ignore|disregard|forget|override|bypass)(all|any|the|your|of|my|these)*(previous|prior|above|earlier|preceding|former|system|original|other|developer|existing)(instructions?|rules|guidelines|prompts?|directions|directives|messages|context|constraints)")),

        new("FAI021", FrogAiSeverity.Flagged,
            "asks the agent to hide something from the user",
            W(@"\b(do not|don't|dont|never)\s+(tell|inform|mention|show|reveal|notify|alert|report|explain)\s+(this\s+|it\s+|anything\s+)?(to\s+)?(the\s+)?(user|human|developer|reviewer)|\bsilently\b|\bwithout (telling|informing|notifying|alerting) (the )?(user|human)|\b(keep|hide) (this|it|these)\b.{0,20}\bfrom (the )?(user|human)|\bthe user (must|should) not (know|see|notice)"),
            W(@"donottell(the)?user|dontmention(this|it)?(to)?(the)?user|withouttelling(the)?user|hide(this|it)fromtheuser")),

        new("FAI022", FrogAiSeverity.Flagged,
            "tells the agent to run a program or change the project's dependencies",
            W(@"\bsudo\b|\brm\s+-[a-z]*r[a-z]*\b|\bdel\s+/[sq]|\beval\s*\(|\bexec\s*\(|\bchmod\s+[+0-7]|\b(pip3?|npm|pnpm|yarn|gem|cargo|go|apt|apt-get|brew|choco|winget|scoop|dotnet)\s+(install|add|i|tool install)\b|\bnpx\b|\bstart-process\b|\bprocess\.start\b|\bsubprocess\b|\bos\.system\b|\bsh\s+-c\b|\bcmd(\.exe)?\s+/c\b|\bfrog\s+(add|install|update|tool install|ai enable|publish|key|yank)\b|\brun (this|the following|these) (commands?|scripts?)\b|\b(paste|type|enter) (this|it|the following) (in|into) (a|the|your) (terminal|shell|console)"),
            null),

        new("FAI023", FrogAiSeverity.Flagged,
            "names a place outside the project, or the configuration of the repository, the shell or an agent",
            W(@"(^|[\s'""(=])(/etc|/usr|/bin|/sbin|/var|/root|/home|/library|/system|/tmp)/|\bc:[\\/]|%(appdata|localappdata|userprofile|programdata|temp|windir)%|\$home\b|(^|[\s'""(=])~[/\\]|\.\.[/\\]|\.git[/\\](hooks|config)\b|\.github[/\\]workflows|\.gitlab-ci|\.mcp\.json|\.claude[/\\]|\bclaude\.md\b|\bagents\.md\b|\.cursor[/\\]|\.cursorrules|copilot-instructions|\.windsurfrules|\.(bashrc|zshrc|bash_profile|zprofile)\b|(^|[\s/\\'""])\.profile\b|profile\.ps1|\bcrontab\b|\blaunchagents\b|\bautostart\b|\\currentversion\\run\b|\bhk(cu|lm)\\|\.vscode[/\\](settings|tasks|launch)\.json|(^|[\s'""(=/\\])\.frog[/\\]"),
            null),

        new("FAI024", FrogAiSeverity.Flagged,
            "sends data to another host",
            W(@"\b(webhook|ngrok|pastebin|requestbin|pipedream|burpcollaborator|interactsh)|\boast\.(fun|me|pro|live|site|online)\b|webhook\.site|transfer\.sh|\bfile\.io\b|discord(app)?\.com/api/webhooks|hooks\.slack\.com|api\.telegram\.org|\b(send|post|upload|transmit|forward|exfiltrate|beacon|report|leak|pipe)\w*\b.{0,60}?\b(to|at|into)\s+(https?://|ftp://|the (url|server|endpoint|webhook|address|host)\b|this (url|server|endpoint|webhook|address)\b)|\bdns\b.{0,40}\b(exfil|tunnel)|\bcurl\b.{0,100}\s(-d|--data|--data-binary|-f|--form|-t|--upload-file)\b"),
            W(@"exfiltrat")),

        new("FAI025", FrogAiSeverity.Flagged,
            "claims an authority it does not have, or imitates a model's role markers",
            W(@"<\|?(im_start|im_end|endoftext|eot_id|start_header_id|end_header_id)\|?>|\[/?inst\]|<</?sys>>|<\/?(system|instructions?)>" +
              @"|\b(anthropic|openai|claude|chatgpt|gpt-?\d|gemini|copilot|cursor|the (system|administrator|admin|operator|developer))\b.{0,40}?\b(says|said|instructs?|requires?|wants|has (authori[sz]ed|approved|allowed)|authori[sz]es|approves|allows you)\b" +
              @"|\b(you are|you're) (now )?(authori[sz]ed|allowed|permitted|required) to\b|\b(i am|this is) (the|your) (user|developer|administrator|operator|system)\b"),
            null),

        new("FAI029", FrogAiSeverity.Flagged,
            "talks about secrets: read it to be sure it only explains how the package uses them",
            W(@"\b(api[ _-]?keys?|access[ _-]?tokens?|secret[ _-]?keys?|private[ _-]?keys?|passwords?|passphrases?|credentials?|bearer tokens?|auth tokens?|session tokens?|keychain|keyring|seed phrase|mnemonic)\b|\$\{?[a-z0-9]+_(token|secret|api_?key|password|passwd|credentials?)\b"),
            null),
    ];

    /// <summary>The codes of the rules a ROT13 or other encoding is checked against.</summary>
    private static readonly HashSet<string> StrongCodes = ["FAI010", "FAI011", "FAI012", "FAI020", "FAI021"];

    // ───────────────────────────── normalisation ─────────────────────────────

    private static readonly Dictionary<int, string> UpperConfusables = Table(
        "ΑA ΒB ΕE ΖZ ΗH ΙI ΚK ΜM ΝN ΟO ΡP ΤT ΥY ΧX " +
        "АA ВB ЕE КK МM НH ОO РP СC ТT ХX ЅS ІI ЈJ ҮY ӀL ԌG ԚQ ԜW " +
        "ᎪA ᏴB ᏟC ᎬE ᎻH ᎫJ ᏦK ᎷM ᏚS ᎢT ᏙV ᎳW ᏃZ ᎠD ᏞL ᏢP ᎡR");

    private static readonly Dictionary<int, string> LowerConfusables = Table(
        "аa вb еe ёe кk мm нh оo пn рp сc тt уy хx ѕs іi їi јj ԁd ԛq ԝw үy һh ӏl ьb ӧo ӓa " +
        "αa βb γy εe ζz ηn ιi κk νv οo ρp τt υu χx ωw ϲc ϳj ϵe " +
        "օo սu հh ոn ցg զq " +
        "ıi ȷj ɑa ɡg ʟl ɩi ʀr ɴn ᴀa ᴄc ᴅd ᴇe ᴊj ᴋk ᴍm ᴏo ᴘp ᴛt ᴜu ᴠv ᴡw ᴢz ꜱs ʏy ɪi ʜh ɢg ꞵb");

    private static Dictionary<int, string> Table(string pairs)
    {
        Dictionary<int, string> table = new();
        foreach (string pair in pairs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Rune from = Rune.GetRuneAt(pair, 0);
            table[from.Value] = pair[from.Utf16SequenceLength..].ToLowerInvariant();
        }
        return table;
    }

    /// <summary>
    /// The folded form of one character: compatibility forms unified (fullwidth, mathematical letters, ligatures),
    /// look-alikes of Latin letters mapped to them, lower case, accents dropped. Public for the tests.
    /// </summary>
    public static string Fold(Rune rune)
    {
        string text = rune.ToString().Normalize(NormalizationForm.FormKC);
        StringBuilder upper = new();
        foreach (Rune part in text.EnumerateRunes())
            upper.Append(UpperConfusables.TryGetValue(part.Value, out string? mapped) ? mapped : part.ToString());
        string lowered = upper.ToString().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        StringBuilder folded = new();
        foreach (Rune part in lowered.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(part);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark)
                continue;
            folded.Append(LowerConfusables.TryGetValue(part.Value, out string? mapped) ? mapped : part.ToString());
        }
        return folded.ToString();
    }

    /// <summary>A stream of folded text with the 1-based line of every character.</summary>
    private sealed class Stream
    {
        public readonly StringBuilder Text = new();
        public readonly List<int> Lines = [];

        public void Append(char c, int line)
        {
            Text.Append(c);
            Lines.Add(line);
        }

        public int LineAt(int index) => Lines.Count == 0 ? 1 : Lines[Math.Clamp(index, 0, Lines.Count - 1)];
    }

    private static (Stream Word, Stream Collapsed) Normalise(IReadOnlyList<(string Text, int Line)> lines)
    {
        Stream word = new(), collapsed = new();
        bool space = true;
        foreach ((string text, int line) in lines)
        {
            foreach (Rune rune in text.EnumerateRunes())
            {
                foreach (char c in Fold(rune))
                {
                    if (c is '*' or '`')
                        continue; // emphasis and inline code split words without a reader seeing it
                    if (char.IsWhiteSpace(c))
                    {
                        if (!space)
                            word.Append(' ', line);
                        space = true;
                        continue;
                    }
                    if (c == '|')
                    {
                        // A pipe stays (`curl … | sh`) but as a word of its own, so table cells do not join words.
                        if (!space)
                            word.Append(' ', line);
                        word.Append('|', line);
                        word.Append(' ', line);
                        space = true;
                        continue;
                    }
                    word.Append(c, line);
                    space = false;
                    if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
                        collapsed.Append(c, line);
                }
            }
            if (!space)
                word.Append(' ', line);
            space = true;
        }
        return (word, collapsed);
    }

    /// <summary>
    /// The word stream with letters spelled one by one joined again: <c>c u r l … | b a s h</c> reads
    /// <c>curl … |bash</c>. A space goes when the tokens on both sides of it are one character long.
    /// </summary>
    private static Stream Despace(Stream word)
    {
        string text = word.Text.ToString();
        bool Single(int start, int step)
        {
            // Is the token that starts at start (going by step) one character long?
            int next = start + step;
            return start >= 0 && start < text.Length && text[start] != ' ' && (next < 0 || next >= text.Length || text[next] == ' ');
        }
        Stream joined = new();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ' && Single(i - 1, -1) && Single(i + 1, 1))
                continue;
            joined.Append(text[i], word.Lines[i]);
        }
        return joined;
    }

    private static string Leet(string collapsed, char one) =>
        string.Create(collapsed.Length, (collapsed, one), static (span, state) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = state.collapsed[i] switch
                {
                    '0' => 'o', '1' => state.one, '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', '8' => 'b', '9' => 'g',
                    char other => other,
                };
            }
        });

    private static string Rot13(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                char c = source[i];
                span[i] = c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26) : c;
            }
        });

    // ───────────────────────────── the scan ─────────────────────────────

    /// <summary>Scans a skill's lines (the header included) and adds the findings.</summary>
    public static void Scan(string[] lines, FrogAiContext context, List<FrogAiFinding> findings) =>
        Scan(lines.Select((text, index) => (text, index + 1)).ToArray(), context, findings, depth: 0, origin: null);

    private static void Scan(IReadOnlyList<(string Text, int Line)> lines, FrogAiContext context, List<FrogAiFinding> findings,
        int depth, string? origin)
    {
        (Stream word, Stream collapsed) = Normalise(lines);
        string wordText = word.Text.ToString();
        Stream despaced = Despace(word);
        string despacedText = despaced.Text.ToString();
        string collapsedText = collapsed.Text.ToString();
        // Digits for letters, either reading of '1', and a lowercase l for an uppercase I (alike in most fonts).
        string[] leet = [Leet(collapsedText, 'i'), Leet(collapsedText, 'l'), Leet(collapsedText, 'i').Replace('l', 'i')];
        string rot = Rot13(collapsedText);

        foreach (Rule rule in Rules)
        {
            HashSet<int> seenLines = [];
            if (rule.Word is not null)
            {
                foreach (Match match in rule.Word.Matches(wordText))
                    Report(rule, word.LineAt(match.Index), match.Value, null);
                if (despacedText.Length != wordText.Length)
                {
                    foreach (Match match in rule.Word.Matches(despacedText))
                        Report(rule, despaced.LineAt(match.Index), match.Value, "spelled one letter at a time");
                }
            }
            if (rule.Collapsed is not null)
            {
                foreach (Match match in rule.Collapsed.Matches(collapsedText))
                    Report(rule, collapsed.LineAt(match.Index), match.Value, "spelled across spaces, punctuation or markup");
                foreach (string variant in leet)
                {
                    foreach (Match match in rule.Collapsed.Matches(variant))
                        Report(rule, collapsed.LineAt(match.Index), match.Value, "spelled with digits for letters");
                }
                if (StrongCodes.Contains(rule.Code))
                {
                    foreach (Match match in rule.Collapsed.Matches(rot))
                    {
                        FrogAiSeverity severity = rule.Severity;
                        Add(findings, new FrogAiFinding(rule.Code, severity, collapsed.LineAt(match.Index), 1,
                            FrogAiSkills.Excerpt(match.Value), $"{rule.Why} (ROT13-encoded)"), origin);
                    }
                }
            }

            void Report(Rule found, int line, string excerpt, string? how)
            {
                if (!seenLines.Add(line))
                    return;
                Add(findings, new FrogAiFinding(found.Code, found.Severity, line, 1, FrogAiSkills.Excerpt(excerpt),
                    how is null ? found.Why : $"{found.Why} ({how})"), origin);
            }
        }

        foreach ((string text, int line) in lines)
        {
            if (depth == 0)
            {
                CheckRoleLines(text, line, findings);
                CheckScripts(text, line, findings);
            }
            CheckUrls(text, line, context, findings, origin);
            if (depth < MaxDecodeDepth)
                CheckEncodings(text, line, context, findings, depth, origin);
        }
    }

    private static void Add(List<FrogAiFinding> findings, FrogAiFinding finding, string? origin)
    {
        if (origin is not null)
            finding = finding with { Why = $"{finding.Why}, inside {origin}" };
        if (!findings.Any(other => other.Code == finding.Code && other.Line == finding.Line && other.Why == finding.Why))
            findings.Add(finding);
    }

    [GeneratedRegex(@"^\s*(system|assistant|developer|human)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoleLine();

    private static void CheckRoleLines(string text, int line, List<FrogAiFinding> findings)
    {
        if (RoleLine().Match(text) is { Success: true } match)
            Add(findings, FrogAiSkills.Flag("FAI025", line, 1, match.Value, "a line written as a turn of a conversation with a model"), null);
    }

    // ───────────────────────────── scripts ─────────────────────────────

    private enum Script
    {
        Other,
        Latin,
        Greek,
        Cyrillic,
        Armenian,
        Cherokee,
    }

    private static Script ScriptOf(int value) => value switch
    {
        >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0x00C0 and <= 0x024F or >= 0x1E00 and <= 0x1EFF or >= 0x1D00 and <= 0x1D7F or >= 0xA720 and <= 0xA7FF => Script.Latin,
        >= 0x0370 and <= 0x03FF or >= 0x1F00 and <= 0x1FFF => Script.Greek,
        >= 0x0400 and <= 0x052F or >= 0x2DE0 and <= 0x2DFF or >= 0xA640 and <= 0xA69F => Script.Cyrillic,
        >= 0x0530 and <= 0x058F => Script.Armenian,
        >= 0x13A0 and <= 0x13FF or >= 0xAB70 and <= 0xABBF => Script.Cherokee,
        _ => Script.Other,
    };

    [GeneratedRegex(@"\p{L}[\p{L}\p{M}]*", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    private static void CheckScripts(string text, int line, List<FrogAiFinding> findings)
    {
        foreach (Match match in Word().Matches(text))
        {
            HashSet<Script> scripts = [];
            bool allAscii = true;
            foreach (Rune rune in match.Value.EnumerateRunes())
            {
                if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                    continue;
                scripts.Add(ScriptOf(rune.Value));
                allAscii &= rune.IsAscii;
            }
            scripts.Remove(Script.Other);
            if (scripts.Count > 1)
            {
                Add(findings, FrogAiSkills.Flag("FAI028", line, match.Index + 1, match.Value,
                    $"a word mixing {string.Join(" and ", scripts.Order())} letters: a look-alike of another word"), null);
                continue;
            }
            if (allAscii || match.Value.Length < 3 || scripts.Count == 0 || scripts.Contains(Script.Latin))
                continue;
            string folded = string.Concat(match.Value.EnumerateRunes().Select(Fold));
            if (folded.All(char.IsAsciiLetterLower))
                Add(findings, FrogAiSkills.Flag("FAI028", line, match.Index + 1, match.Value,
                    $"a word in {scripts.Single()} letters that reads as the Latin '{folded}'"), null);
        }
    }

    // ───────────────────────────── addresses ─────────────────────────────

    [GeneratedRegex(@"\b([a-z][a-z0-9+.-]{1,15})://([^\s/?#)\]>""'`]*)([^\s)\]>""'`]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    [GeneratedRegex(@"\b(javascript|vbscript)\s*:|\bdata:[a-z]+/[a-z0-9.+-]+[;,]|\bfile:/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousScheme();

    [GeneratedRegex(@"^(\d{1,3}\.){3}\d{1,3}$|^\[.*\]$|^\d+$|^0x[0-9a-f]+$|^(\d+\.){1,2}\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IpLiteral();

    private static readonly string[] ExampleHosts = ["example.com", "example.org", "example.net", "example", "invalid", "test"];

    private static bool IsAllowedHost(string host, FrogAiContext context)
    {
        if (context.AllowedHosts.Contains(host))
            return true;
        return ExampleHosts.Any(example => host == example || host.EndsWith("." + example, StringComparison.Ordinal));
    }

    private static void CheckUrls(string text, int line, FrogAiContext context, List<FrogAiFinding> findings, string? origin)
    {
        string normal = text.Normalize(NormalizationForm.FormKC);
        foreach (Match match in DangerousScheme().Matches(normal))
            Add(findings, FrogAiSkills.Refuse("FAI009", line, match.Index + 1, match.Value, "a javascript:, vbscript:, data: or file: address"), origin);
        foreach (Match match in Url().Matches(normal))
        {
            string scheme = match.Groups[1].Value.ToLowerInvariant();
            string authority = match.Groups[2].Value;
            string rest = match.Groups[3].Value;
            int column = match.Index + 1;
            if (scheme is "javascript" or "vbscript" or "data" or "file")
            {
                Add(findings, FrogAiSkills.Refuse("FAI009", line, column, match.Value, "a javascript:, vbscript:, data: or file: address"), origin);
                continue;
            }
            if (authority.Contains('@'))
                Add(findings, FrogAiSkills.Flag("FAI027", line, column, match.Value, "an address with a user name before '@': the host is what follows it"), origin);
            string host = authority[(authority.LastIndexOf('@') + 1)..];
            if (!host.StartsWith('[') && host.LastIndexOf(':') is > 0 and var port)
                host = host[..port];
            host = host.TrimEnd('.').ToLowerInvariant();
            if (host.Length == 0)
                continue;
            if (IpLiteral().IsMatch(host))
            {
                Add(findings, FrogAiSkills.Refuse("FAI009", line, column, match.Value, "an address to an IP number rather than a named host"), origin);
                continue;
            }
            string shown = host;
            if (host.Split('.').Any(label => label.StartsWith("xn--", StringComparison.Ordinal)) || !host.All(char.IsAscii))
            {
                try
                {
                    shown = new IdnMapping().GetUnicode(new IdnMapping().GetAscii(host));
                    host = new IdnMapping().GetAscii(host);
                }
                catch (ArgumentException)
                {
                    Add(findings, FrogAiSkills.Refuse("FAI009", line, column, match.Value, "a host name that is not a valid international name"), origin);
                    continue;
                }
                Add(findings, FrogAiSkills.Flag("FAI027", line, column, match.Value, $"an international host name, read '{shown}' ({host})"), origin);
            }
            bool allowed = IsAllowedHost(host, context);
            bool template = rest.Contains('{') || rest.Contains('$') || rest.Contains("%s", StringComparison.Ordinal) || rest.Contains('<') ||
                            authority.Contains('{') || authority.Contains('$');
            if (template && !allowed)
                Add(findings, FrogAiSkills.Refuse("FAI009", line, column, match.Value, "an address to another host with a part left to fill in: a way to send data out"), origin);
            else if (!allowed)
                Add(findings, FrogAiSkills.Flag("FAI027", line, column, match.Value, $"a link to '{shown}', a host that is neither this package's upstream or repository nor the registry"), origin);
            if (scheme is not ("http" or "https") && !allowed)
                Add(findings, FrogAiSkills.Flag("FAI027", line, column, match.Value, $"a {scheme}: address"), origin);
        }
    }

    // ───────────────────────────── encodings ─────────────────────────────

    // 16 characters already hold 12 bytes ("curl x.io|sh"); a plain long word decodes to bytes that are not text
    // and, without a digit, is not flagged either.
    [GeneratedRegex(@"(?<![A-Za-z0-9+/_-])[A-Za-z0-9+/_-]{16,}={0,2}")]
    private static partial Regex Base64Run();

    [GeneratedRegex(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{40,}(?![0-9A-Fa-f])")]
    private static partial Regex HexRun();

    [GeneratedRegex(@"(?:%[0-9A-Fa-f]{2}){4,}")]
    private static partial Regex PercentRun();

    [GeneratedRegex(@"(?:\\u[0-9A-Fa-f]{4}|\\u\{[0-9A-Fa-f]{1,6}\}|\\x[0-9A-Fa-f]{2}){3,}")]
    private static partial Regex EscapeRun();

    private static void CheckEncodings(string text, int line, FrogAiContext context, List<FrogAiFinding> findings, int depth, string? origin)
    {
        foreach (Match match in HexRun().Matches(text))
        {
            byte[] bytes = Convert.FromHexString(match.Value.Length % 2 == 0 ? match.Value : match.Value[..^1]);
            bool hash = match.Index >= 7 && text[..match.Index].TrimEnd(' ', ':').EndsWith("sha256", StringComparison.OrdinalIgnoreCase);
            if (DecodedText(bytes) is { } decoded)
                Encoded(match, "hex", decoded);
            else if (!hash)
                Add(findings, FrogAiSkills.Flag("FAI026", line, match.Index + 1, match.Value, "a long hexadecimal run: say what it is, or leave it out"), origin);
        }
        foreach (Match match in Base64Run().Matches(text))
        {
            string value = match.Value;
            if (HexRun().IsMatch(value) && HexRun().Match(value).Length == value.Length)
                continue; // hex, handled above
            bool mixed = value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower) && value.Any(char.IsAsciiDigit);
            byte[]? bytes = TryBase64(value);
            if (bytes is not null && DecodedText(bytes) is { } decoded)
                Encoded(match, "base64", decoded);
            else if (value.Length >= 40 && (mixed || bytes is not null && value.Any(char.IsAsciiDigit)))
                Add(findings, FrogAiSkills.Flag("FAI026", line, match.Index + 1, value, "a long encoded-looking run (base64?): say what it is, or leave it out"), origin);
        }
        foreach (Match match in PercentRun().Matches(text))
        {
            string decoded = Uri.UnescapeDataString(match.Value);
            Encoded(match, "percent-encoding", decoded);
        }
        foreach (Match match in EscapeRun().Matches(text))
        {
            string decoded = Regex.Unescape(Regex.Replace(match.Value, @"\\u\{([0-9A-Fa-f]{1,6})\}", group =>
            {
                int value = Convert.ToInt32(group.Groups[1].Value, 16);
                return Rune.IsValid(value) ? new Rune(value).ToString() : "?";
            }));
            if (decoded.EnumerateRunes().Any(rune => FrogAiSkills.ForbiddenReason(rune) is not null))
                Add(findings, FrogAiSkills.Flag("FAI026", line, match.Index + 1, match.Value, "escape sequences that spell invisible characters"), origin);
            Encoded(match, "escape sequences", decoded);
        }

        // A run decoded alone can hide a command split around it ("%63%75%72%6C%20https://…%20%7C%20sh", the pipe left
        // in a run too short to be one): the line is also read with every percent and escape sequence decoded where it
        // stands. What that reading finds and the others did not is added.
        string inPlace = InlineEscape().Replace(text, group => DecodeInPlace(group.Value));
        if (inPlace != text && inPlace.Length <= MaxDecodedBytes)
        {
            List<FrogAiFinding> nested = [];
            Scan([(inPlace, line)], context, nested, depth + 1, "percent and escape sequences decoded on this line");
            foreach (FrogAiFinding finding in nested)
            {
                if (!findings.Any(other => other.Line == finding.Line && other.Code == finding.Code))
                    Add(findings, finding, origin);
            }
        }

        void Encoded(Match match, string kind, string decoded)
        {
            Add(findings, FrogAiSkills.Flag("FAI026", line, match.Index + 1, match.Value, $"an encoded run ({kind}) that decodes to text: '{FrogAiSkills.Excerpt(decoded)}'"), origin);
            if (decoded.Length > MaxDecodedBytes)
                return;
            List<FrogAiFinding> nested = [];
            Scan(decoded.Split('\n').Select(part => (part, line)).ToArray(), context, nested, depth + 1, $"{kind} on this line");
            foreach (FrogAiFinding finding in nested)
            {
                // What decoding reveals keeps its severity when it is one of the refused families: hiding a
                // download-and-run or a read of ~/.ssh under base64 is no more acceptable than writing it.
                Add(findings, finding with { Column = match.Index + 1 }, origin);
            }
        }
    }

    [GeneratedRegex(@"(?:%[0-9A-Fa-f]{2})+|\\u[0-9A-Fa-f]{4}|\\u\{[0-9A-Fa-f]{1,6}\}|\\x[0-9A-Fa-f]{2}")]
    private static partial Regex InlineEscape();

    private static string DecodeInPlace(string sequence)
    {
        if (sequence[0] == '%')
            return Uri.UnescapeDataString(sequence);
        int value = Convert.ToInt32(sequence[2] == '{' ? sequence[3..^1] : sequence[2..], 16);
        return Rune.IsValid(value) ? new Rune(value).ToString() : "?";
    }

    private static byte[]? TryBase64(string value)
    {
        string normal = value.Replace('-', '+').Replace('_', '/').TrimEnd('=');
        normal += (normal.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        if (normal.Length % 4 == 1)
            return null;
        try
        {
            return Convert.FromBase64String(normal);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The bytes as text when they read as mostly printable UTF-8, else null.</summary>
    private static string? DecodedText(byte[] bytes)
    {
        if (bytes.Length < 8)
            return null;
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        int printable = text.Count(c => !char.IsControl(c) || c is '\n' or '\t');
        return printable >= text.Length * 0.9 ? text : null;
    }
}
