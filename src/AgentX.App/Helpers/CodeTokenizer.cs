using System.Text.RegularExpressions;

namespace AgentX.App.Helpers;

/// <summary>What a stretch of code is, as far as its ink is concerned.</summary>
public enum CodePart
{
    /// <summary>Names, spaces and everything no rule speaks for.</summary>
    Text,
    Keyword,
    Type,
    String,
    Comment,
    Number,
    Function,
    Operator,
}

/// <summary>A stretch of code that is all one part.</summary>
public readonly record struct CodeToken(string Text, CodePart Part);

/// <summary>
/// Splits the code in a message into parts, by simple patterns per language. It reads one line of
/// thought at a time and does not parse, so an unusual construct may be inked as plain text.
/// </summary>
public static class CodeTokenizer
{
    // A language's patterns are prepared the first time it is seen: preparing all of them for the
    // first code block held up the window.
    private static readonly Dictionary<string, Lazy<Rule[]>> Languages = ByName(
        (CSharp, ["csharp", "cs", "c#"]),
        (Python, ["python", "py"]),
        (JavaScript, ["javascript", "js", "jsx"]),
        (TypeScript, ["typescript", "ts", "tsx"]),
        (Sql, ["sql"]),
        (Json, ["json"]),
        (Html, ["html", "xml", "xaml", "svg"]),
        (Rust, ["rust", "rs"]),
        (Go, ["go", "golang"]),
        (Java, ["java", "kotlin"]),
        (Bash, ["bash", "sh", "shell", "zsh", "powershell"]),
        (Yaml, ["yaml", "yml"]),
        (Css, ["css", "scss"]),
        (Cpp, ["cpp", "c", "c++"]));

    /// <summary>Whether there are patterns for the language named on a code block.</summary>
    public static bool IsSupported(string? language) =>
        !string.IsNullOrEmpty(language) && Languages.ContainsKey(language);

    /// <summary>
    /// The parts of <paramref name="code"/> in order; put together they are the code again. Code in a
    /// language without patterns is one plain part.
    /// </summary>
    public static IReadOnlyList<CodeToken> Split(string code, string? language)
    {
        if (string.IsNullOrEmpty(code)) return [];
        if (string.IsNullOrEmpty(language) || !Languages.TryGetValue(language, out var rules))
        {
            return [new CodeToken(code, CodePart.Text)];
        }

        var tokens = new List<CodeToken>();
        var position = 0;
        foreach (var (start, length, part) in MatchesOf(rules.Value, code))
        {
            // What starts inside an earlier match belongs to it: a number in a comment is comment
            if (start < position) continue;

            if (start > position) tokens.Add(new CodeToken(code[position..start], CodePart.Text));
            tokens.Add(new CodeToken(code.Substring(start, length), part));
            position = start + length;
        }

        if (position < code.Length) tokens.Add(new CodeToken(code[position..], CodePart.Text));
        return tokens;
    }

    /// <summary>Every match in the order of the code, the longer first where two start together.</summary>
    private static IEnumerable<(int Start, int Length, CodePart Part)> MatchesOf(Rule[] rules, string code) =>
        rules
            .SelectMany(rule => rule.Pattern.Matches(code)
                .Select(match => rule.CaptureGroup > 0 ? match.Groups[rule.CaptureGroup] : match)
                .Where(match => match.Length > 0)
                .Select(match => (match.Index, match.Length, rule.Part)))
            .OrderBy(match => match.Index)
            .ThenByDescending(match => match.Length);

    private static Dictionary<string, Lazy<Rule[]>> ByName(params (Func<Rule[]> Rules, string[] Names)[] languages)
    {
        var byName = new Dictionary<string, Lazy<Rule[]>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rules, names) in languages)
        {
            var prepared = new Lazy<Rule[]>(rules);
            foreach (var name in names) byName[name] = prepared;
        }

        return byName;
    }

    private static Rule Mark(
        string pattern, CodePart part, RegexOptions options = RegexOptions.None, int captureGroup = 0) =>
        new(new Regex(pattern, options), part, captureGroup);

    private sealed record Rule(Regex Pattern, CodePart Part, int CaptureGroup);

    private static Rule[] CSharp() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"@""(?:[^""]|"""")*""", CodePart.String),
        Mark(@"\$""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)'", CodePart.String),
        Mark(@"\b(abstract|as|async|await|base|bool|break|byte|case|catch|char|checked|class|const|continue|decimal|default|delegate|do|double|else|enum|event|explicit|extern|false|finally|fixed|float|for|foreach|goto|if|implicit|in|int|interface|internal|is|lock|long|namespace|new|null|object|operator|out|override|params|private|protected|public|readonly|record|ref|return|sbyte|sealed|short|sizeof|stackalloc|static|string|struct|switch|this|throw|true|try|typeof|uint|ulong|unchecked|unsafe|ushort|using|var|virtual|void|volatile|while|yield|when|and|or|not|with|init|required|global)\b", CodePart.Keyword),
        Mark(@"\b(Task|List|Dictionary|IEnumerable|IReadOnlyList|Action|Func|Nullable|Span|Memory|CancellationToken|ILogger|StringBuilder|Exception|Guid|DateTime|TimeSpan|Uri)\b", CodePart.Type),
        Mark(@"\b[A-Z][a-zA-Z0-9]*(?=\s*[<(.])", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[fFdDmM]?\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+", CodePart.Operator),
    ];

    private static Rule[] Python() =>
    [
        Mark(@"#.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"(""""""[\s\S]*?""""""|'''[\s\S]*?''')", CodePart.String),
        Mark(@"f""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"f'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"\b(and|as|assert|async|await|break|class|continue|def|del|elif|else|except|False|finally|for|from|global|if|import|in|is|lambda|None|nonlocal|not|or|pass|raise|return|True|try|while|with|yield)\b", CodePart.Keyword),
        Mark(@"\b(int|float|str|bool|list|dict|tuple|set|bytes|type|object|range|enumerate|map|filter|zip|len|print|super|self|cls)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[jJ]?\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~@:]+", CodePart.Operator),
    ];

    private static Rule[] JavaScript() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"`(?:[^`\\]|\\.)*`", CodePart.String),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"\b(async|await|break|case|catch|class|const|continue|debugger|default|delete|do|else|export|extends|false|finally|for|from|function|get|if|import|in|instanceof|let|new|null|of|return|set|static|super|switch|this|throw|true|try|typeof|undefined|var|void|while|with|yield)\b", CodePart.Keyword),
        Mark(@"\b(Array|Boolean|Date|Error|Function|JSON|Map|Math|Number|Object|Promise|Proxy|RegExp|Set|String|Symbol|WeakMap|WeakSet|console|document|window)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_$]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[eE]?[+-]?\d*n?\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+|=>", CodePart.Operator),
    ];

    private static Rule[] TypeScript() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"`(?:[^`\\]|\\.)*`", CodePart.String),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"\b(abstract|as|async|await|break|case|catch|class|const|continue|debugger|declare|default|delete|do|else|enum|export|extends|false|finally|for|from|function|get|if|implements|import|in|instanceof|interface|is|keyof|let|namespace|new|null|of|override|private|protected|public|readonly|return|satisfies|set|static|super|switch|this|throw|true|try|type|typeof|undefined|var|void|while|with|yield)\b", CodePart.Keyword),
        Mark(@"\b(any|boolean|bigint|never|number|object|string|symbol|unknown|void|Array|Promise|Record|Partial|Required|Readonly|Pick|Omit|Exclude|Extract|ReturnType|Parameters)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_$]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[eE]?[+-]?\d*n?\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+|=>", CodePart.Operator),
    ];

    private static Rule[] Sql() =>
    [
        Mark(@"--.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"\b(?i)(SELECT|FROM|WHERE|INSERT|INTO|UPDATE|SET|DELETE|CREATE|ALTER|DROP|TABLE|INDEX|VIEW|JOIN|INNER|LEFT|RIGHT|OUTER|CROSS|ON|AND|OR|NOT|IN|IS|NULL|AS|ORDER|BY|GROUP|HAVING|LIMIT|OFFSET|UNION|ALL|DISTINCT|COUNT|SUM|AVG|MIN|MAX|BETWEEN|LIKE|EXISTS|CASE|WHEN|THEN|ELSE|END|BEGIN|COMMIT|ROLLBACK|TRANSACTION|PRIMARY|KEY|FOREIGN|REFERENCES|CONSTRAINT|DEFAULT|VALUES|ADD|COLUMN)\b", CodePart.Keyword),
        Mark(@"\b(?i)(INTEGER|TEXT|REAL|BLOB|VARCHAR|CHAR|INT|BIGINT|FLOAT|DOUBLE|DECIMAL|BOOLEAN|DATE|TIMESTAMP|DATETIME)\b", CodePart.Type),
        Mark(@"\b\d+\.?\d*\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|]+", CodePart.Operator),
    ];

    private static Rule[] Json() =>
    [
        Mark(@"""(?:[^""\\]|\\.)*""\s*(?=:)", CodePart.Function),  // keys
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"\b(true|false|null)\b", CodePart.Keyword),
        Mark(@"-?\b\d+\.?\d*([eE][+-]?\d+)?\b", CodePart.Number),
        Mark(@"[{}\[\]:,]", CodePart.Operator),
    ];

    private static Rule[] Html() =>
    [
        Mark(@"<!--[\s\S]*?-->", CodePart.Comment),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"</?[a-zA-Z][\w:.-]*", CodePart.Keyword),
        Mark(@"/?>", CodePart.Keyword),
        Mark(@"\b[a-zA-Z:_][\w:.-]*(?==)", CodePart.Type),
        Mark(@"&\w+;", CodePart.Number),
    ];

    private static Rule[] Rust() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)'", CodePart.String),
        Mark(@"\b(as|async|await|break|const|continue|crate|dyn|else|enum|extern|false|fn|for|if|impl|in|let|loop|match|mod|move|mut|pub|ref|return|self|Self|static|struct|super|trait|true|type|unsafe|use|where|while|yield)\b", CodePart.Keyword),
        Mark(@"\b(i8|i16|i32|i64|i128|isize|u8|u16|u32|u64|u128|usize|f32|f64|bool|char|str|String|Vec|Box|Rc|Arc|Option|Result|HashMap|HashSet|BTreeMap)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[fFuUiI]?\d*\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+|->|=>", CodePart.Operator),
    ];

    private static Rule[] Go() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"`[^`]*`", CodePart.String),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)'", CodePart.String),
        Mark(@"\b(break|case|chan|const|continue|default|defer|else|fallthrough|for|func|go|goto|if|import|interface|map|package|range|return|select|struct|switch|type|var)\b", CodePart.Keyword),
        Mark(@"\b(bool|byte|complex64|complex128|error|float32|float64|int|int8|int16|int32|int64|rune|string|uint|uint8|uint16|uint32|uint64|uintptr|nil|true|false|iota)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[eE]?[+-]?\d*\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~:]+|:=|<-", CodePart.Operator),
    ];

    private static Rule[] Java() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)'", CodePart.String),
        Mark(@"\b(abstract|assert|boolean|break|byte|case|catch|char|class|const|continue|default|do|double|else|enum|extends|false|final|finally|float|for|goto|if|implements|import|instanceof|int|interface|long|native|new|null|package|private|protected|public|return|short|static|strictfp|super|switch|synchronized|this|throw|throws|transient|true|try|void|volatile|while|var|yield|sealed|permits|record)\b", CodePart.Keyword),
        Mark(@"\b(String|Integer|Boolean|Double|Float|Long|Short|Byte|Character|Object|Class|List|Map|Set|ArrayList|HashMap|HashSet|Optional|Stream|CompletableFuture|Exception)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[fFdDlL]?\b", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+|->", CodePart.Operator),
    ];

    private static Rule[] Bash() =>
    [
        Mark(@"#.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'[^']*'", CodePart.String),
        Mark(@"\b(if|then|else|elif|fi|for|while|do|done|case|esac|in|function|return|local|export|source|alias|unalias|set|unset|readonly|declare|typeset|shift|select|until|break|continue|exit|trap|eval|exec)\b", CodePart.Keyword),
        Mark(@"\b(echo|printf|cd|ls|mkdir|rm|cp|mv|cat|grep|sed|awk|find|sort|uniq|wc|head|tail|curl|wget|git|docker|npm|yarn|pip|sudo|chmod|chown|kill|ps|ssh|scp)\b", CodePart.Function),
        Mark(@"\$\{?[a-zA-Z_]\w*\}?", CodePart.Type),
        Mark(@"\b\d+\.?\d*\b", CodePart.Number),
        Mark(@"[|&;><]+|&&|\|\||>>|<<", CodePart.Operator),
    ];

    private static Rule[] Yaml() =>
    [
        Mark(@"#.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'[^']*'", CodePart.String),
        Mark(@"^[\w.-]+(?=\s*:)", CodePart.Function, RegexOptions.Multiline),
        Mark(@"\b(true|false|yes|no|null|~)\b", CodePart.Keyword),
        Mark(@"\b\d+\.?\d*\b", CodePart.Number),
        Mark(@"[:\-|>]", CodePart.Operator),
    ];

    private static Rule[] Css() =>
    [
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)*'", CodePart.String),
        Mark(@"[.#][\w-]+", CodePart.Keyword),
        Mark(@"@[\w-]+", CodePart.Keyword),
        Mark(@"\b(inherit|initial|unset|none|auto|block|inline|flex|grid|absolute|relative|fixed|sticky|solid|dashed|dotted|hidden|visible|scroll|center|left|right|top|bottom|normal|bold|italic|underline|transparent|important)\b", CodePart.Keyword),
        Mark(@"[\w-]+(?=\s*:)", CodePart.Function),
        Mark(@"#[0-9a-fA-F]{3,8}\b", CodePart.Number),
        Mark(@"\b\d+\.?\d*(px|em|rem|%|vh|vw|deg|s|ms)?\b", CodePart.Number),
        Mark(@"[{};:,]", CodePart.Operator),
    ];

    private static Rule[] Cpp() =>
    [
        Mark(@"//.*$", CodePart.Comment, RegexOptions.Multiline),
        Mark(@"/\*[\s\S]*?\*/", CodePart.Comment),
        Mark(@"#\s*\w+.*$", CodePart.Keyword, RegexOptions.Multiline),
        Mark(@"""(?:[^""\\]|\\.)*""", CodePart.String),
        Mark(@"'(?:[^'\\]|\\.)'", CodePart.String),
        Mark(@"\b(alignas|alignof|auto|bool|break|case|catch|char|char8_t|char16_t|char32_t|class|concept|const|consteval|constexpr|constinit|continue|co_await|co_return|co_yield|decltype|default|delete|do|double|else|enum|explicit|export|extern|false|float|for|friend|goto|if|inline|int|long|mutable|namespace|new|noexcept|nullptr|operator|private|protected|public|register|requires|return|short|signed|sizeof|static|static_assert|static_cast|struct|switch|template|this|thread_local|throw|true|try|typedef|typeid|typename|union|unsigned|using|virtual|void|volatile|wchar_t|while)\b", CodePart.Keyword),
        Mark(@"\b(size_t|int8_t|int16_t|int32_t|int64_t|uint8_t|uint16_t|uint32_t|uint64_t|string|vector|map|set|array|unique_ptr|shared_ptr|optional|pair|tuple|function)\b", CodePart.Type),
        Mark(@"\b(std|cout|cin|endl|printf|scanf|malloc|free|memcpy|strlen|strcmp)\b", CodePart.Type),
        Mark(@"\b([a-zA-Z_]\w*)\s*(?=\()", CodePart.Function, captureGroup: 1),
        Mark(@"\b\d+\.?\d*[fFlLuU]*\b", CodePart.Number),
        Mark(@"0x[0-9a-fA-F]+", CodePart.Number),
        Mark(@"[+\-*/%=!<>&|^~?:]+|->|::", CodePart.Operator),
    ];
}
