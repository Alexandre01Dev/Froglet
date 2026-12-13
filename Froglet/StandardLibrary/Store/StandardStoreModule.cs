using Froglet.Hosting;

namespace Froglet.StandardLibrary.Store;

/// <summary>
/// <c>std.store</c>: the types a reload hands a program about its store fields (Docs/froglet/store.md). The fields
/// themselves are declared with <c>store var name: Type = value</c>; this module holds what a host chooses (the policy
/// for removed and retyped fields) and what a migration hook receives (the old fields, the new ones, the conflicts).
/// </summary>
/// <example>
/// <code>
/// include std.store as store;
///
/// p.onReload(fun(change: store.Change): Void {
///     if (change.typeOf("lives") == "Int") {
///         change.set("hearts", (change.value("lives") as Int) * 2);
///         change.accept("lives");
///     }
/// });
/// </code>
/// </example>
public sealed class StandardStoreModule : IFletGeneratedModuleProvider
{
    /// <summary>The module's name: <c>include std.store as store;</c>.</summary>
    public const string Name = "std.store";

    /// <summary>The Froglet source of the module.</summary>
    public const string Text = """
        /// What a reload does with a store field the new code no longer declares: `drop` it (the default) or `refuse`
        /// the reload, the old version running on.
        export enum OnRemoved { drop, refuse }

        /// What a reload does with a store field whose type changed in a way that loses data: `reset` it to its new
        /// initialiser (the default) or `refuse` the reload. Widening (Int to Float, T to T?) always keeps the value.
        export enum OnRetyped { reset, refuse }

        /// One store field: its name, its type as written, and its value.
        export class Field {
            var name: String;
            var type: String;
            var value: Any?;

            init(name: String, type: String, value: Any?) {
                this.name = name;
                this.type = type;
                this.value = value;
            }
        }

        /// A reload in progress, as a migration hook sees it: the old version's fields with their values, the new
        /// version's with their initial values, and the conflicts the policy will decide. `set` writes a value into
        /// the new version; `accept` lets a conflict go through the policy's default (drop or reset).
        export class Change {
            var old: List<Field>;
            var incoming: List<Field>;
            var conflicts: List<String>;
            var setter: fun(String, Any?): Void;
            var accepter: fun(String): Void;

            init(old: List<Field>, incoming: List<Field>, conflicts: List<String>, setter: fun(String, Any?): Void, accepter: fun(String): Void) {
                this.old = old;
                this.incoming = incoming;
                this.conflicts = conflicts;
                this.setter = setter;
                this.accepter = accepter;
            }

            /// Whether the old version had the field `name`.
            fun had(name: String): Bool {
                for (field in this.old) {
                    if (field.name == name) { return true; }
                }
                return false;
            }

            /// The old value of the field `name`, null when the old version had no such field.
            fun value(name: String): Any? {
                for (field in this.old) {
                    if (field.name == name) { return field.value; }
                }
                return null;
            }

            /// The old type of the field `name`, as written, or "" when the old version had no such field.
            fun typeOf(name: String): String {
                for (field in this.old) {
                    if (field.name == name) { return field.type; }
                }
                return "";
            }

            /// Writes `value` into the new version's field `name`: it is then neither kept, reset nor a conflict.
            fun set(name: String, value: Any?) {
                var write = this.setter;
                write(name, value);
            }

            /// Lets the conflict on `name` (a removed field, a retyped one) go through: dropped or reset.
            fun accept(name: String) {
                var take = this.accepter;
                take(name);
            }
        }

        /// Fields from a flat list name, type, value, name, type, value, …: how a runner hands them over.
        export fun fieldsOf(flat: List<Any?>): List<Field> {
            List<Field> fields = [];
            var index = 0;
            while (index + 2 < flat.length) {
                fields.add(Field(flat[index] as String, flat[index + 1] as String, flat[index + 2]));
                index = index + 3;
            }
            return fields;
        }

        """;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "std.store:1");

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
