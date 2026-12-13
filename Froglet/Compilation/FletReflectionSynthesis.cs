using System.Text;
using Froglet.Compilation.Semantics;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>Emit plain Froglet descriptors for closed types requested by this module. No runtime assembly access.</summary>
public static class FletReflectionSynthesis
{
    internal static string Entry(string type) => "__typeInfo_" + FletJsonDecodeSynthesis.Mangle(type);

    /// <summary>Declarations shared with tooling for modules that request descriptors.</summary>
    public const string Schema = """
        record FieldInfo { name: String, typeName: String, isReadOnly: Bool }
        record TypeInfo {
            name: String, fullName: String, kind: String, isNullable: Bool,
            arguments: List<TypeInfo>, fields: List<FieldInfo>, methods: List<String>, variants: List<String>
        }
        """;

    internal static string? Generate(SyntaxTree tree)
    {
        if (!tree.Text.ToString().Contains("typeOf", StringComparison.Ordinal))
            return null;
        var calls = tree.Root.DescendantsAndSelf().OfType<GenericConstructionExpressionSyntax>()
            .Where(c => c.Type is { BaseName: "typeOf", TypeArguments.Count: 1, IsNullable: false } && c.Arguments.Count == 0)
            .Select(c => c.Type.TypeArguments[0]).ToArray();
        if (calls.Length == 0)
            return null;
        Dictionary<string, StatementSyntax> declarations = new(StringComparer.Ordinal);
        foreach (var statement in tree.Root.Statements)
        {
            var node = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (node is FunctionDeclarationSyntax { Identifier.Text: "typeOf", TypeParameters: not null })
                return null;
            string? name = node switch
            {
                RecordDeclarationSyntax r => r.Identifier.Text,
                ClassDeclarationSyntax c => c.Identifier.Text,
                InterfaceDeclarationSyntax i => i.Identifier.Text,
                NewtypeDeclarationSyntax n => n.Identifier.Text,
                EnumDeclarationSyntax e => e.Identifier.Text,
                _ => null
            };
            if (name is not null)
                declarations.TryAdd(name, node);
        }

        StringBuilder code = new(Schema);
        HashSet<string> emitted = new(StringComparer.Ordinal);
        foreach (var type in calls)
            Emit(type);
        code.AppendLine().AppendLine("fun typeByName(fullName: String): TypeInfo? {");
        foreach (string type in emitted.Order(StringComparer.Ordinal))
            code.AppendLine($"    if (fullName == {Quote(type)}) {{ return {Entry(type)}(); }}");
        code.AppendLine("    return null;").AppendLine("}");
        return code.ToString();

        void Emit(TypeReferenceSyntax type)
        {
            if (!emitted.Add(type.Name))
                return;
            foreach (var argument in type.TypeArguments)
                Emit(argument);
            var declaration = declarations.GetValueOrDefault(type.BaseName);
            string kind = declaration switch
            {
                RecordDeclarationSyntax => "record",
                ClassDeclarationSyntax c => c.IsStruct ? "struct" : "class",
                EnumDeclarationSyntax => "enum",
                InterfaceDeclarationSyntax => "interface",
                NewtypeDeclarationSyntax => "newtype",
                _ when type.IsFunction => "function",
                _ when type.TypeArguments.Count > 0 => "generic",
                _ when type.BaseName is "String" or "Int" or "Bool" or "Float" or "Number" or "Byte"
                    or "Int8" or "Int16" or "Int32" or "Int64" or "UInt8" or "UInt16" or "UInt32" or "UInt64"
                    or "Float32" or "Float64" => "primitive",
                _ => "named"
            };
            List<string> fields = [];
            IEnumerable<string> methods = [], variants = [];
            if (declaration is RecordDeclarationSyntax record)
            {
                var substitutions = new Dictionary<string, string>(StringComparer.Ordinal);
                if (record.TypeParameters is { } parameters)
                    foreach (var (key, value) in parameters.Names.Zip(type.TypeArguments))
                        substitutions[key] = value.Name;
                foreach (var field in record.Fields)
                    fields.Add(Field(field.Identifier.Text, GenericTypeNames.Substitute(field.Type.Name, substitutions), true));
            }
            if (declaration is ClassDeclarationSyntax owner)
                foreach (var field in owner.Members.OfType<VariableDeclarationSyntax>().Where(f => !f.IsPrivate && !f.IsStatic))
                    fields.Add(Field(field.Identifier.Text, field.Type?.Name ?? "Any", field.IsReadonly || field.Keyword?.Text == "const"));
            if (declaration is NewtypeDeclarationSyntax alias)
                fields.Add(Field("value", alias.UnderlyingType.Name, true));
            if (declaration is EnumDeclarationSyntax enumeration)
                variants = enumeration.Variants.Select(v => Quote(v.Identifier.Text));
            if (declaration is ClassDeclarationSyntax or InterfaceDeclarationSyntax)
            {
                var members = declaration is ClassDeclarationSyntax c ? c.Members : ((InterfaceDeclarationSyntax)declaration).Members;
                methods = members.OfType<FunctionDeclarationSyntax>().Where(m => !m.IsStatic)
                    .Select(m => Quote(m.Identifier.Text)).Distinct(StringComparer.Ordinal);
            }
            string arguments = ListOf("TypeInfo", type.TypeArguments.Select(t => Entry(t.Name) + "()"));
            code.AppendLine().AppendLine($"fun {Entry(type.Name)}(): TypeInfo {{")
                .Append($"    return TypeInfo(name: {Quote(type.BaseName)}, fullName: {Quote(type.Name)}, kind: {Quote(kind)}, ")
                .Append($"isNullable: {Bool(type.IsNullable)}, arguments: {arguments}, fields: {ListOf("FieldInfo", fields)}, ")
                .AppendLine($"methods: {ListOf("String", methods)}, variants: {ListOf("String", variants)});")
                .AppendLine("}");
        }
    }

    private static string Bool(bool flag) => flag ? "true" : "false";
    // Only identifier tokens and canonical type names are emitted here.
    private static string Quote(string text) => "\"" + text + "\"";
    private static string Field(string name, string type, bool readOnly) =>
        $"FieldInfo(name: {Quote(name)}, typeName: {Quote(type)}, isReadOnly: {Bool(readOnly)})";

    private static string ListOf(string element, IEnumerable<string> items)
    {
        string contents = string.Join(", ", items);
        return contents.Length == 0 ? $"List<{element}>()" : $"[{contents}]";
    }
}
