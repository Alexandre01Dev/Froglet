using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// <c>Future.all(futures)</c> and <c>Future.any(futures)</c> (FROGLET_SPEC.md §10.1): ordinary Froglet the compiler
/// writes for the module that calls them, over <c>Future.from</c> and <c>then</c>, so that every backend that runs
/// Futures runs them. <see cref="BytecodeCompiler"/> calls <see cref="AllName"/> and <see cref="AnyName"/> in place of
/// the two receiver calls.
/// </summary>
internal static class FletFutureSynthesis
{
    /// <summary>The function the compiler calls for <c>Future.all(futures)</c>.</summary>
    public const string AllName = "__future_all";

    /// <summary>The function the compiler calls for <c>Future.any(futures)</c>.</summary>
    public const string AnyName = "__future_any";

    /// <summary>Whether <paramref name="call"/> is written <c>Future.all(…)</c> or <c>Future.any(…)</c>.</summary>
    public static bool IsCombinatorCall(CallExpressionSyntax call, out string name)
    {
        name = string.Empty;
        if (call.Target is not MemberAccessExpressionSyntax
            {
                Receiver: NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Future },
                NameToken.Text: "all" or "any"
            } member)
        {
            return false;
        }
        name = member.NameToken.Text;
        return true;
    }

    /// <summary>The text the combinators need appended, or null when the module calls neither.</summary>
    public static string? Generate(SyntaxTree tree)
    {
        string text = tree.Text.ToString();
        if (!text.Contains("Future.a", StringComparison.Ordinal) ||
            !tree.Root.DescendantsAndSelf().OfType<CallExpressionSyntax>().Any(call => IsCombinatorCall(call, out _)))
        {
            return null;
        }
        // Each Future is observed by its own `then`, so a failure the combinator has already settled past is not
        // reported again as unobserved (FLET2032).
        return $$"""

            // Future.all and Future.any, written by the compiler (FletFutureSynthesis).
            fun {{AllName}}<T>(futures: List<Future<T>>): Future<List<T>> {
                return Future.from(fun(complete: fun(Result<List<T>, Error>): Void) {
                    var count = futures.length;
                    Map<Int, T> values = {};
                    var settled = false;
                    if (count == 0) {
                        List<T> none = [];
                        complete(Ok(none));
                        return;
                    }
                    for (index in 0..count) {
                        const at = index;
                        futures[at].then(fun(outcome: Result<T, Error>) {
                            if (settled) {
                                return;
                            }
                            match (outcome) {
                                Ok(value) => {
                                    values[at] = value;
                                    if (values.length == count) {
                                        settled = true;
                                        List<T> ordered = [];
                                        for (i in 0..count) {
                                            ordered.add(values[i]);
                                        }
                                        complete(Ok(ordered));
                                    }
                                },
                                Err(error) => {
                                    settled = true;
                                    complete(Err(error));
                                }
                            }
                        });
                    }
                });
            }
            fun {{AnyName}}<T>(futures: List<Future<T>>): Future<T> {
                return Future.from(fun(complete: fun(Result<T, Error>): Void) {
                    var count = futures.length;
                    Map<Int, Error> errors = {};
                    var settled = false;
                    if (count == 0) {
                        complete(Err(Error("FutureEmpty", "Future.any needs at least one Future.")));
                        return;
                    }
                    for (index in 0..count) {
                        const at = index;
                        futures[at].then(fun(outcome: Result<T, Error>) {
                            if (settled) {
                                return;
                            }
                            match (outcome) {
                                Ok(value) => {
                                    settled = true;
                                    complete(Ok(value));
                                },
                                Err(error) => {
                                    errors[at] = error;
                                    if (errors.length == count) {
                                        settled = true;
                                        complete(Err(errors[0]));
                                    }
                                }
                            }
                        });
                    }
                });
            }

            """.ReplaceLineEndings("\n");
    }
}
