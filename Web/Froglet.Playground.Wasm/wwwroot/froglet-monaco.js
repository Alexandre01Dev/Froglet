// Froglet in Monaco: the language registration (grammar, brackets, themes) and an LSP client
// that talks to the Froglet language server running in wasm (FrogletPlayground.lsp()).
//
// The grammar comes from Editors/Language/froglet-language.json, the metadata every Froglet
// editor is generated from, so keywords and types here cannot drift from the other editors.
// Semantic tokens from the server then refine what the grammar cannot know (parameter,
// property, class...).

const LANGUAGE_ID = "froglet";
const DOCUMENT_URI = "file:///main.flet";
const CHANGE_DEBOUNCE_MS = 220;

const LSP_COMPLETION_KIND_NAMES = {
    1: "Text", 2: "Method", 3: "Function", 4: "Constructor", 5: "Field", 6: "Variable", 7: "Class",
    8: "Interface", 9: "Module", 10: "Property", 11: "Unit", 12: "Value", 13: "Enum", 14: "Keyword",
    15: "Snippet", 16: "Color", 17: "File", 18: "Reference", 19: "Folder", 20: "EnumMember",
    21: "Constant", 22: "Struct", 23: "Event", 24: "Operator", 25: "TypeParameter",
};

/** Registers the Froglet language, its grammar and the two playground themes. */
export function registerFrogletLanguage(monaco, meta) {
    const keywords = Object.values(meta.keywords).flat();
    const typeNames = meta.types.map(type => type.name);

    monaco.languages.register({ id: LANGUAGE_ID, extensions: meta.extensions, aliases: ["Froglet", "flet"] });
    monaco.languages.setLanguageConfiguration(LANGUAGE_ID, {
        comments: { lineComment: meta.comments.line, blockComment: meta.comments.block },
        brackets: meta.brackets,
        autoClosingPairs: [
            { open: "{", close: "}" }, { open: "[", close: "]" }, { open: "(", close: ")" },
            { open: "\"", close: "\"", notIn: ["string"] },
        ],
        surroundingPairs: [{ open: "{", close: "}" }, { open: "[", close: "]" }, { open: "(", close: ")" }, { open: "\"", close: "\"" }],
        indentationRules: { increaseIndentPattern: /\{[^}]*$/, decreaseIndentPattern: /^\s*\}/ },
    });
    monaco.languages.setMonarchTokensProvider(LANGUAGE_ID, {
        keywords,
        typeNames,
        tokenizer: {
            root: [
                [/[A-Za-z_][\w]*/, { cases: { "@keywords": "keyword", "@typeNames": "type", "@default": "identifier" } }],
                { include: "@whitespace" },
                [/"/, "string", "@string"],
                [/\d+(\.\d+)?([eE][+-]?\d+)?[a-zA-Z]*/, "number"],
                [/[{}()[\]]/, "@brackets"],
                [/[=!<>+\-*/%&|?.:]+/, "operator"],
                [/[;,@]/, "delimiter"],
            ],
            whitespace: [
                [/\s+/, "white"],
                [/\/\*/, "comment", "@comment"],
                [/\/\/.*$/, "comment"],
            ],
            comment: [
                [/[^/*]+/, "comment"],
                [/\*\//, "comment", "@pop"],
                [/[/*]/, "comment"],
            ],
            string: [
                [/\$\{/, { token: "delimiter.bracket", next: "@interpolation" }],
                [/[^\\"$]+/, "string"],
                [/\\./, "string.escape"],
                [/\$/, "string"],
                [/"/, "string", "@pop"],
            ],
            interpolation: [
                [/\}/, { token: "delimiter.bracket", next: "@pop" }],
                { include: "root" },
            ],
        },
    });

    // Token colours, grammar and semantic tokens alike (semantic rules are matched by the
    // legend's type names).
    const palette = {
        dark: { keyword: "c792ea", type: "7fd1c7", string: "c3e88d", number: "f78c6c", comment: "6b7785",
                operator: "89ddff", function: "82aaff", class: "ffcb6b", parameter: "f0b27a", property: "a6d189", namespace: "7fd1c7" },
        light: { keyword: "8839ef", type: "117a82", string: "2f7d32", number: "c2410c", comment: "7c8594",
                 operator: "0f6f8f", function: "1d4ed8", class: "a16207", parameter: "b45309", property: "3f7d20", namespace: "117a82" },
    };
    for (const [name, base, colors, background] of [
        ["froglet-dark", "vs-dark", palette.dark, "#14181d"],
        ["froglet-light", "vs", palette.light, "#ffffff"],
    ]) {
        monaco.editor.defineTheme(name, {
            base,
            inherit: true,
            rules: [
                { token: "keyword", foreground: colors.keyword },
                { token: "type", foreground: colors.type },
                { token: "string", foreground: colors.string },
                { token: "string.escape", foreground: colors.operator },
                { token: "number", foreground: colors.number },
                { token: "comment", foreground: colors.comment, fontStyle: "italic" },
                { token: "operator", foreground: colors.operator },
                { token: "function", foreground: colors.function },
                { token: "method", foreground: colors.function },
                { token: "class", foreground: colors.class },
                { token: "interface", foreground: colors.class },
                { token: "parameter", foreground: colors.parameter },
                { token: "property", foreground: colors.property },
                { token: "namespace", foreground: colors.namespace },
                { token: "variable" },
            ],
            colors: { "editor.background": background },
        });
    }
}

/** Snippets of the language metadata, offered with the server's completions. */
function snippetItems(monaco, meta, range) {
    return (meta.snippets ?? [])
        // Game lifecycle handlers need the engine, which a playground does not have.
        .filter(snippet => !snippet.label.startsWith("ongame"))
        .map(snippet => ({
            label: snippet.label,
            kind: monaco.languages.CompletionItemKind.Snippet,
            detail: snippet.detail,
            insertText: snippet.insertText,
            insertTextRules: monaco.languages.CompletionItemInsertTextRule.InsertAsSnippet,
            range,
            sortText: "~" + snippet.label,
        }));
}

/**
 * An LSP client for one Monaco model, over FrogletPlayground.lsp().
 * Full-text sync, debounced; every request first flushes the pending change, so answers are
 * always about the text on screen.
 */
export class FrogletLanguageClient {
    constructor(monaco, playground, meta, { onDiagnostics, onStatus, documentUri } = {}) {
        this.monaco = monaco;
        // A runnable example compiles inside its package workspace (usePackages): file:///frogpkg/example/main.flet.
        this.documentUri = documentUri ?? DOCUMENT_URI;
        this.playground = playground;
        this.meta = meta;
        this.onDiagnostics = onDiagnostics ?? (() => {});
        this.onStatus = onStatus ?? (() => {});
        this.nextId = 1;
        this.version = 0;
        this.timer = null;
        this.dirty = false;
        this.model = null;
        this.disposables = [];
    }

    async request(method, params) {
        const id = this.nextId++;
        const messages = await this.playground.lsp({ jsonrpc: "2.0", id, method, params });
        let result = null;
        for (const message of messages) {
            if (message.id === id) {
                if (message.error) throw new Error(message.error.message);
                result = message.result;
            } else {
                this.handleNotification(message);
            }
        }
        return result;
    }

    async notify(method, params) {
        const messages = await this.playground.lsp({ jsonrpc: "2.0", method, params });
        for (const message of messages) this.handleNotification(message);
    }

    handleNotification(message) {
        if (message.method !== "textDocument/publishDiagnostics" || !this.model) return;
        const { diagnostics, version } = message.params;
        if (version != null && version !== this.version) return;   // an older text
        const severity = { 1: "Error", 2: "Warning", 3: "Info", 4: "Hint" };
        const markers = diagnostics.map(d => ({
            severity: this.monaco.MarkerSeverity[severity[d.severity] ?? "Error"],
            message: d.message,
            code: d.code,
            source: "froglet",
            startLineNumber: d.range.start.line + 1,
            startColumn: d.range.start.character + 1,
            endLineNumber: d.range.end.line + 1,
            endColumn: d.range.end.character + 1,
        }));
        this.monaco.editor.setModelMarkers(this.model, "froglet-lsp", markers);
        this.onDiagnostics(diagnostics);
    }

    async start(model) {
        this.model = model;
        this.onStatus("starting");
        const init = await this.request("initialize", {
            processId: null,
            clientInfo: { name: "froglet-playground" },
            capabilities: { general: { positionEncodings: ["utf-16"] } },
            rootUri: null,
        });
        await this.notify("initialized", {});
        this.legend = init.capabilities.semanticTokensProvider?.legend;
        this.serverInfo = init.serverInfo;
        this.version = model.getVersionId();
        await this.notify("textDocument/didOpen", {
            textDocument: { uri: this.documentUri, languageId: LANGUAGE_ID, version: this.version, text: model.getValue() },
        });
        this.registerProviders();
        this.disposables.push(model.onDidChangeContent(() => {
            this.dirty = true;
            clearTimeout(this.timer);
            this.timer = setTimeout(() => this.flush(), CHANGE_DEBOUNCE_MS);
        }));
        this.onStatus("ready", init.serverInfo);
    }

    async flush() {
        clearTimeout(this.timer);
        if (!this.dirty || !this.model) return;
        this.dirty = false;
        this.version = this.model.getVersionId();
        await this.notify("textDocument/didChange", {
            textDocument: { uri: this.documentUri, version: this.version },
            contentChanges: [{ text: this.model.getValue() }],
        });
    }

    position(position) {
        return { textDocument: { uri: this.documentUri }, position: { line: position.lineNumber - 1, character: position.column - 1 } };
    }

    range(range) {
        return new this.monaco.Range(range.start.line + 1, range.start.character + 1, range.end.line + 1, range.end.character + 1);
    }

    registerProviders() {
        const monaco = this.monaco;
        const client = this;
        const kinds = monaco.languages.CompletionItemKind;

        this.disposables.push(monaco.languages.registerCompletionItemProvider(LANGUAGE_ID, {
            triggerCharacters: ["."],
            async provideCompletionItems(model, position, context) {
                await client.flush();
                const result = await client.request("textDocument/completion", client.position(position));
                const word = model.getWordUntilPosition(position);
                const range = new monaco.Range(position.lineNumber, word.startColumn, position.lineNumber, word.endColumn);
                const suggestions = (result?.items ?? []).map(item => ({
                    label: item.label,
                    kind: kinds[LSP_COMPLETION_KIND_NAMES[item.kind]] ?? kinds.Text,
                    detail: item.detail,
                    documentation: item.documentation ? { value: item.documentation.value ?? String(item.documentation) } : undefined,
                    insertText: item.insertText ?? item.label,
                    range,
                }));
                const afterDot = model.getLineContent(position.lineNumber)[word.startColumn - 2] === ".";
                if (!afterDot && context.triggerCharacter !== ".") suggestions.push(...snippetItems(monaco, client.meta, range));
                return { suggestions };
            },
        }));

        this.disposables.push(monaco.languages.registerHoverProvider(LANGUAGE_ID, {
            async provideHover(model, position) {
                await client.flush();
                const result = await client.request("textDocument/hover", client.position(position));
                if (!result) return null;
                return { contents: [{ value: result.contents.value }], range: result.range ? client.range(result.range) : undefined };
            },
        }));

        this.disposables.push(monaco.languages.registerDefinitionProvider(LANGUAGE_ID, {
            async provideDefinition(model, position) {
                await client.flush();
                const result = await client.request("textDocument/definition", client.position(position));
                return (result ?? []).map(location => ({ uri: model.uri, range: client.range(location.range) }));
            },
        }));

        this.disposables.push(monaco.languages.registerDocumentSymbolProvider(LANGUAGE_ID, {
            displayName: "Froglet",
            async provideDocumentSymbols() {
                await client.flush();
                const toSymbol = symbol => ({
                    name: symbol.name,
                    detail: symbol.detail ?? "",
                    kind: Math.max(0, symbol.kind - 1),   // LSP kinds are Monaco's plus one
                    tags: [],
                    range: client.range(symbol.range),
                    selectionRange: client.range(symbol.selectionRange),
                    children: (symbol.children ?? []).map(toSymbol),
                });
                return ((await client.request("textDocument/documentSymbol", { textDocument: { uri: client.documentUri } })) ?? []).map(toSymbol);
            },
        }));

        if (this.legend) {
            const legend = this.legend;
            this.disposables.push(monaco.languages.registerDocumentSemanticTokensProvider(LANGUAGE_ID, {
                getLegend: () => legend,
                async provideDocumentSemanticTokens() {
                    await client.flush();
                    const result = await client.request("textDocument/semanticTokens/full", { textDocument: { uri: client.documentUri } });
                    return { data: new Uint32Array(result?.data ?? []) };
                },
                releaseDocumentSemanticTokens() {},
            }));
        }
    }

    dispose() {
        clearTimeout(this.timer);
        for (const disposable of this.disposables) disposable.dispose();
        this.disposables = [];
    }
}
