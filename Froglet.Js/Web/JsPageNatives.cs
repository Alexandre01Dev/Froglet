using Froglet.StandardLibrary.Dom;

namespace Froglet.Js.Web;

/// <summary>
/// The JavaScript of std.dom's and std.json's natives in a web build: each is the browser's own DOM call (DomApi.Js),
/// or a helper of the <c>fl</c> (page) and <c>fj</c> (JSON) runtime chunks where the web's call needs a check the
/// native host makes too (attribute names and URLs, refused elements, bounds).
/// </summary>
internal static class JsPageNatives
{
    /// <summary>One native: its template, whether its first argument is a receiver, its parameter count.</summary>
    internal sealed record Native(string Js, bool HasReceiver, int Arity, bool ReturnsBool);

    private static readonly Lazy<Dictionary<string, Native>> s_natives = new(Build);

    /// <summary>The native called <paramref name="qualifiedName"/>, when it is one of std.dom's or std.json's.</summary>
    public static bool TryGet(string qualifiedName, out Native? native) =>
        s_natives.Value.TryGetValue(qualifiedName, out native);

    private static Dictionary<string, Native> Build()
    {
        Dictionary<string, Native> natives = new(StringComparer.Ordinal);
        foreach (DomMember member in DomApi.Members)
        {
            bool receiver = member.Kind is not (DomMemberKind.Global or DomMemberKind.Function);
            natives[DomApi.ModuleName + "." + member.FlatName] = new Native(member.Js, receiver, member.FlatArity,
                (member.Kind == DomMemberKind.Set ? member.Parameters[0].Type : member.Return) == "Bool");
        }
        foreach (JsonMember member in StandardJsonModule.Members)
        {
            bool receiver = member.Kind != DomMemberKind.Function;
            natives[StandardJsonModule.ModuleName + "." + member.FlatName] = new Native(member.Js, receiver,
                member.Parameters.Length + (receiver ? 1 : 0), member.Return == "Bool");
        }
        return natives;
    }
}
