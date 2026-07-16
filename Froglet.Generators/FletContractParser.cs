using System;
using System.Collections.Generic;

namespace Froglet.Generators;

internal static class FletContractParser
{
    public static FletFileContract Parse(string path, string source)
    {
        Parser parser = new(FletTokenizer.Tokenize(source));
        return parser.Parse(path);
    }

    private sealed class Parser
    {
        private readonly IReadOnlyList<FletToken> _tokens;
        private int _position;

        public Parser(IReadOnlyList<FletToken> tokens)
        {
            _tokens = tokens;
        }

        private FletToken Current => Peek(0);

        public FletFileContract Parse(string path)
        {
            List<FletClassContract> classes = new();
            List<FletGlobalContract> globals = new();
            int braceDepth = 0;
            while (Current.Kind != FletTokenKind.End)
            {
                if (Current.Text == "{")
                {
                    braceDepth++;
                    Next();
                    continue;
                }
                if (Current.Text == "}")
                {
                    braceDepth = Math.Max(0, braceDepth - 1);
                    Next();
                    continue;
                }
                if (braceDepth != 0 || !Match("export"))
                {
                    Next();
                    continue;
                }

                SkipNewLines();
                if (Current.Text == "class" || Current.Text == "struct")
                {
                    FletClassContract? declaration = ParseClass(Current.Text == "struct");
                    if (declaration is not null)
                        classes.Add(declaration);
                }
                else
                {
                    FletGlobalContract? global = ParseGlobal();
                    if (global is not null)
                        globals.Add(global);
                }
            }

            return new FletFileContract(path, classes, globals);
        }

        private FletClassContract? ParseClass(bool isStruct)
        {
            Next();
            if (Current.Kind != FletTokenKind.Identifier)
                return null;

            string name = Next().Text;
            while (Current.Kind != FletTokenKind.End && Current.Text != "{")
                Next();
            if (!Match("{"))
                return null;

            List<FletFieldContract> fields = new();
            List<FletMethodContract> methods = new();
            int depth = 1;
            while (Current.Kind != FletTokenKind.End && depth > 0)
            {
                if (Current.Text == "{")
                {
                    depth++;
                    Next();
                    continue;
                }
                if (Current.Text == "}")
                {
                    depth--;
                    Next();
                    continue;
                }
                if (depth != 1 || Current.Kind == FletTokenKind.NewLine || Current.Text == ";")
                {
                    Next();
                    continue;
                }
                bool isStatic = false;
                bool isPrivate = false;
                bool isReadOnly = false;
                bool isConst = false;
                bool consumedModifier;
                do
                {
                    consumedModifier = false;
                    if (Current.Text == "static")
                    {
                        isStatic = true;
                        Next();
                        consumedModifier = true;
                    }
                    else if (Current.Text == "private")
                    {
                        isPrivate = true;
                        Next();
                        consumedModifier = true;
                    }
                    else if (Current.Text == "readonly")
                    {
                        isReadOnly = true;
                        Next();
                        consumedModifier = true;
                    }
                    else if (Current.Text == "const")
                    {
                        isConst = true;
                        Next();
                        consumedModifier = true;
                    }
                    else if (Current.Text == "var")
                    {
                        Next();
                        consumedModifier = true;
                    }
                } while (consumedModifier);

                if (Current.Text == "fun")
                {
                    FletMethodContract? method = ParseMethod(isStatic);
                    if (method is not null)
                        methods.Add(method);
                    continue;
                }
                if (Current.Text == "init")
                {
                    SkipMember();
                    continue;
                }

                FletFieldContract? field = ParseField(isStatic, isPrivate, isReadOnly, isConst);
                if (field is not null)
                    fields.Add(field);
                else
                    Next();
            }

            return new FletClassContract(name, isStruct, fields, methods);
        }

        private FletFieldContract? ParseField(
            bool isStatic,
            bool isPrivate,
            bool isReadOnly,
            bool isConst)
        {
            int start = _position;
            if (Current.Kind != FletTokenKind.Identifier)
            {
                _position = start;
                return null;
            }

            string first = Next().Text;
            string name;
            string typeName;
            if (Match(":"))
            {
                name = first;
                typeName = ReadTypeName();
            }
            else
            {
                string possibleTypeName = ReadTypeNameSuffix(first);
                if (Current.Kind == FletTokenKind.Identifier)
                {
                    typeName = possibleTypeName;
                    name = Next().Text;
                }
                else
                {
                    name = first;
                    typeName = "Any";
                }
            }

            if (Current.Text == "=")
            {
                SkipToMemberBoundary();
            }
            else if (Current.Kind == FletTokenKind.NewLine || Current.Text == ";")
            {
                Next();
            }
            else if (Current.Text != "}")
            {
                _position = start;
                return null;
            }

            return new FletFieldContract(name, typeName, isConst, isReadOnly, isPrivate, isStatic);
        }

        private FletMethodContract? ParseMethod(bool isStatic)
        {
            Next();
            if (Current.Kind != FletTokenKind.Identifier)
                return null;

            string name = Next().Text;
            if (!Match("("))
                return null;

            List<FletParameterContract> parameters = new();
            while (Current.Kind != FletTokenKind.End && Current.Text != ")")
            {
                SkipNewLines();
                bool isReference = Match("ref");
                if (Current.Kind != FletTokenKind.Identifier)
                {
                    Next();
                    continue;
                }

                string parameterName = Next().Text;
                string typeName = Match(":") ? ReadTypeName() : "Any";
                parameters.Add(new FletParameterContract(parameterName, typeName, isReference));
                if (!Match(","))
                    SkipNewLines();
            }
            Match(")");
            SkipNewLines();
            string returnType = Match(":") ? ReadTypeName() : "Any";
            SkipMember();
            return new FletMethodContract(name, parameters, returnType, isStatic);
        }

        private FletGlobalContract? ParseGlobal()
        {
            Match("var");
            Match("const");
            if (Current.Kind != FletTokenKind.Identifier)
                return null;

            string first = Next().Text;
            string name;
            string typeName;
            if (Match(":"))
            {
                name = first;
                typeName = ReadTypeName();
            }
            else
            {
                typeName = ReadTypeNameSuffix(first);
                if (Current.Kind != FletTokenKind.Identifier)
                    return null;
                name = Next().Text;
            }

            SkipToMemberBoundary();
            return new FletGlobalContract(name, typeName);
        }

        private string ReadTypeName()
        {
            SkipNewLines();
            return Current.Kind == FletTokenKind.Identifier
                ? ReadTypeNameSuffix(Next().Text)
                : "Any";
        }

        private string ReadTypeNameSuffix(string baseName)
        {
            if (!Match("<"))
                return baseName;

            List<string> arguments = new();
            while (Current.Kind != FletTokenKind.End && Current.Text != ">")
            {
                arguments.Add(ReadTypeName());
                if (!Match(","))
                    break;
            }
            Match(">");
            return baseName + "<" + string.Join(", ", arguments) + ">";
        }

        private void SkipMember()
        {
            while (Current.Kind != FletTokenKind.End && Current.Text != "{" &&
                   Current.Kind != FletTokenKind.NewLine)
            {
                Next();
            }
            if (!Match("{"))
                return;

            int depth = 1;
            while (Current.Kind != FletTokenKind.End && depth > 0)
            {
                if (Current.Text == "{")
                    depth++;
                else if (Current.Text == "}")
                    depth--;
                Next();
            }
        }

        private void SkipToMemberBoundary()
        {
            while (Current.Kind != FletTokenKind.End &&
                   Current.Kind != FletTokenKind.NewLine &&
                   Current.Text != ";")
            {
                Next();
            }
            if (Current.Text == ";" || Current.Kind == FletTokenKind.NewLine)
                Next();
        }

        private void SkipNewLines()
        {
            while (Current.Kind == FletTokenKind.NewLine)
                Next();
        }

        private bool Match(string text)
        {
            if (!string.Equals(Current.Text, text, StringComparison.Ordinal))
                return false;
            Next();
            return true;
        }

        private FletToken Next()
        {
            FletToken token = Current;
            if (_position < _tokens.Count - 1)
                _position++;
            return token;
        }

        private FletToken Peek(int offset)
        {
            int index = _position + offset;
            return index < _tokens.Count ? _tokens[index] : _tokens[_tokens.Count - 1];
        }
    }
}
