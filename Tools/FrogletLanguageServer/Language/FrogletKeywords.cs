namespace Froglet.LanguageServer.Language;

/// <summary>The language's keywords, with a French gloss for the completion list.</summary>
/// <remarks>
/// The list mirrors <c>SyntaxFacts.GetKeywordKind</c>, which is the compiler's own answer to
/// "is this word a keyword". The glosses are written here because the compiler has nowhere to
/// put them: it needs to recognise <c>defer</c>, not to explain it.
/// </remarks>
public static class FrogletKeywords
{
    public static IReadOnlyList<(string Word, string Description)> All { get; } =
    [
        ("var", "Déclare une variable"),
        ("const", "Déclare une constante"),
        ("ref", "Passe ou déclare une référence"),
        ("if", "Exécute selon une condition"),
        ("else", "Branche alternative d'un « if »"),
        ("while", "Répète tant que la condition tient"),
        ("for", "Parcourt une plage ou une collection"),
        ("in", "Source parcourue par un « for »"),
        ("is", "Teste le type d'une valeur"),
        ("break", "Sort de la boucle"),
        ("continue", "Passe à l'itération suivante"),
        ("defer", "Diffère une exécution jusqu'à la sortie de portée"),
        ("using", "Portée dont la ressource est libérée en sortant"),
        ("try", "Ouvre un bloc protégé"),
        ("catch", "Rattrape une erreur du bloc « try »"),
        ("finally", "S'exécute quoi qu'il arrive"),
        ("throw", "Lève une erreur"),
        ("fun", "Déclare une fonction"),
        ("return", "Renvoie une valeur et quitte la fonction"),
        ("on", "Déclare un gestionnaire d'événement"),
        ("event", "Déclare un contrat d'événement"),
        ("emit", "Émet un événement"),
        ("import", "Importe un module"),
        ("include", "Inclut un module dans la portée courante"),
        ("use", "Active une extension de syntaxe"),
        ("as", "Renomme un élément importé"),
        ("exclude", "Retire un élément de la portée"),
        ("export", "Rend un élément visible à l'extérieur"),
        ("abstract", "Type ou membre sans implémentation"),
        ("static", "Membre porté par le type, pas par l'instance"),
        ("override", "Redéfinit un membre hérité"),
        ("class", "Déclare une classe"),
        ("struct", "Déclare une structure"),
        ("interface", "Déclare une interface"),
        ("extends", "Désigne le type de base"),
        ("init", "Déclare un constructeur"),
        ("private", "Membre visible du seul type déclarant"),
        ("readonly", "Membre assignable une seule fois"),
        ("this", "L'instance courante"),
        ("super", "Le type de base"),
        ("true", "Valeur booléenne vraie"),
        ("false", "Valeur booléenne fausse"),
        ("null", "Absence de valeur"),
    ];
}
