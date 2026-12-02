# frogpkg — le registre de paquets Froglet et son site

*Branche `feat/frogpkg`, 02/12/2026. L'équivalent de crates.io + docs.rs pour Froglet. Classe A (CONSIGNES §5).*

## 1. Ce qui existe (lu)

- **`Docs/PACKAGES.md`** : manifeste `froglet.fletproj`, `frog.lock` (format 1, intégrité SHA-256, sans URL de
  registre), résolution, protocole HTTP **v1** (`GET v1/packages/{n}`, `GET v1/packages/{n}/{v}.zip`,
  `GET v1/search?q=`, `PUT v1/packages`), défenses (capacités, délai de 24 h, aucun code à l'installation, jetons
  hachés, propriétaires, typosquatting, débit, licence et upstream).
- **`Froglet.Packages`** : `FrogArchive` (zip déterministe, extraction hostile : chemins, doublons, tailles,
  10 000 entrées, 50/200 Mio), `FrogFolderRegistry` (stockage en dossier, `Describe` valide une archive),
  `FrogHttpRegistry` (client v1), `FrogRegistryServer` (`HttpListener`, sans dépendance), `FrogRegistryTokens`
  (SHA-256, comparaison en temps constant), `FrogRateLimiter`, `FrogNames.AreConfusable`, `FrogResolver`
  (yank, délai), `FrogInstaller`.
- **`Tools/FrogCli`** : `init add remove install update list search publish run registry serve|token`.
- **L20 / D21** (`LILYFRAME_PLAN.md`) : registre `.lilypkg` signé Ed25519, écrit en LilyFrame, Postgres + fichiers,
  `lilyframe.*` réservés, yank, comptes éditeurs, badge vérifié. Le serveur LilyFrame n'existe pas (01/12).

## 2. Ce qui manque

Un produit, pas un outil de dépannage : comptes, jetons à portée et expiration, signatures, yank par l'éditeur,
noms réservés, pages web (accueil, paquet, éditeur, compte), README rendu sans risque, doc par version, mode IA
(`llms.txt`, `.md`), métadonnées en base (dépendants, téléchargements, journal d'audit), CSRF, en-têtes de sécurité,
fuzzing, mutants. `frog registry serve` reste le petit registre auto-hébergé sans dépendance ; **frogpkg** est le
serveur produit.

## 3. Choix (chacun avec son défaut ; ce qui revient à l'utilisateur est dans `QUESTIONS.md`)

| # | Choix | Défaut retenu | Pourquoi |
|---|---|---|---|
| F1 | Un seul registre pour toutes les sortes de paquets | **Oui**, colonne `kind` (`froglet-library` aujourd'hui ; `lilyframe-plugin`, `native-c`, `native-rust`, `native-csharp` réservés) ; un validateur d'archive par sorte | un seul compte, une seule recherche, une seule politique de sécurité ; D21 se branche comme une sorte de plus |
| F2 | Langage du serveur | **C# maintenant** (ASP.NET Core / Kestrel, pages HTML rendues côté serveur, sans JS obligatoire) ; D21 (LilyFrame) quand son côté serveur existera | réutilise `FrogArchive`, `Describe`, `FrogNames` à l'identique : le client et le serveur valident pareil. Le protocole est documenté et versionné : réécrire le serveur ne change rien côté client |
| F3 | Stockage et redondance (**décision de l'utilisateur, 02/12** : « redondant », « des millions d'users comme npm », « une option simple sans trop gros setup, gratuit au début, par exemple le S3 Cloudflare ») | **Un seul binaire, deux profils choisis par la configuration**, sans changer de code : métadonnées **SQLite** ou **Postgres** (même SQL, un dialecte) ; fichiers sur **disque** ou dans un **stockage objet S3** (Cloudflare R2, AWS S3, Backblaze B2, MinIO…). Voir §3 bis | le profil simple tient sur une petite machine et des offres gratuites ; le profil grande échelle ajoute des nœuds sans état derrière un répartiteur |
| F4 | Compatibilité | **protocole v1 inchangé** (octet pour octet sur l'index) + **v2** sous `/api/v2/` ; découverte `GET /.well-known/frogpkg.json` | aucun client existant ne casse ; les champs nouveaux de l'index (`signature`) sont optionnels et ignorés par l'ancien client |
| F5 | Signatures | **Ed25519** (BouncyCastle, MIT, managé) ; l'éditeur signe `frogpkg-sig-v1\n<nom>\n<version>\n<sha256>\n` ; en-tête `Frog-Signature` sur `PUT v1/packages` | lie la signature au nom et à la version (pas de rejeu sur un autre paquet). .NET 10 n'a pas d'Ed25519 seul ; pas de crypto maison |
| F6 | Ce que la signature garantit | une fois qu'un éditeur a une clé, **le serveur refuse ses publications non signées** (un jeton volé seul ne publie plus) ; le client vérifie la signature, **épingle la clé dans `frog.lock`** (`signer`) et refuse un changement de clé ou un retour au non signé sans `--allow-signer-change` | un registre compromis peut changer index et archive, mais pas la clé épinglée chez les projets existants (TOFU, comme SSH) |
| F7 | Éditeur vérifié | badge posé par un administrateur (`frogpkg admin verify <éditeur>`), daté, journalisé ; vérification de domaine (`/.well-known/frogpkg-keys.json`) plus tard | le serveur ne sort pas sur le réseau (127.0.0.1 seulement) |
| F8 | Jetons | `frogpkg_` + 256 bits, stockés en SHA-256, **portées** (`publish`, `yank`, `keys`), restriction optionnelle à des paquets, **expiration** (90 j par défaut), révocables, dernière utilisation notée | moindre privilège ; un jeton de CI ne gère pas les clés |
| F9 | Comptes | mot de passe PBKDF2-SHA256 600 000 tours ; session par cookie `__Host-` aléatoire (stockée hachée), `HttpOnly`, `SameSite=Strict`, 14 jours ; CSRF par jeton synchroniseur + contrôle `Origin`/`Sec-Fetch-Site` | standards OWASP, aucune dépendance |
| F10 | Noms réservés | `std http froglet frog frogpkg frogengine lilyframe lily` et tout nom commençant par `lilyframe_`, `frog_`, `froglet_` (les noms Froglet n'ont pas de point : `lilyframe.*` devient `lilyframe_*`) ; attribués par un admin | D21 |
| F11 | README et doc | Markdig avec **HTML brut désactivé**, URL filtrées dans l'arbre (http, https, mailto, relatives sûres), images externes non chargées, `rel="nofollow noopener noreferrer ugc"` ; CSP stricte sans script en ligne | XSS par construction, pas par liste noire |
| F12 | Doc par version (**décision de l'utilisateur relayée le 02/12** : « je ne veux pas qu'il génère forcément un site […] mais un style de fichier que le frogpckg pourra comprendre et bien afficher ») | **Paquet de doc** dans l'archive, sous `docs/` : `frogdoc.json`, des pages Markdown (renvois `[`sym`]`), `api.json` (modèle frog-docs v1), des exemples. `frog publish` le fabrique ; le registre le **valide à la publication** (codes FD001-FD009, refus clair) et l'**affiche avec son thème** : pages, API par module, renvois, recherche côté serveur, exemples. Mode IA tiré du paquet. Format : `FORMAT.md` de frog-docs, v0 attendue ; le registre suit la forme proposée sur le fil `docs-frogpkg` | un seul rendu, sûr (aucun script, Markdown assaini), et la doc lisible sans le registre |
| F13 | Exposition | écoute **127.0.0.1 seulement** ; toute autre adresse exige `--allow-remote` ; aucun service installé | consigne ; le déploiement est une question (Q4) |
| F14 | Yank | `POST /api/v2/packages/{n}/{v}/yank` (et `unyank`), `frog yank` ; une version retirée reste téléchargeable pour les verrous existants, n'est plus choisie par une plage | sémantique de cargo |

## 3 bis. Deux profils, un binaire

| | **Simple (gratuit au départ)** | **Grande échelle** |
|---|---|---|
| Serveur | 1 nœud `frogpkg serve` (petite VM, ou le homelab derrière Cloudflare Tunnel) | N nœuds identiques, sans état, derrière un répartiteur |
| Métadonnées | SQLite (WAL) ; **sauvegarde en ligne vers R2** toutes les 15 min (`--backup-every`), `frogpkg restore` | Postgres géré (Neon ou Supabase gratuits au départ, puis primaire + réplicas) ; `--db-read` pour les lectures publiques ; migrations sous verrou consultatif |
| Archives, index, doc | **Cloudflare R2** (10 Go gratuits, sortie gratuite) ou disque | R2 / S3 |
| Lectures de `frog` | servies par le nœud, ou **directement par le CDN** : le stockage objet reçoit une copie statique de `v1/packages/<n>` (index) et `v1/packages/<n>/<v>.zip` à chaque publication, yank et dépublication, donc `frog install` marche encore quand tous les nœuds sont en panne | CDN devant le bucket (Cloudflare, gratuit) ; les nœuds ne servent plus que les écritures, le site et la recherche |
| Sessions, débit | en base (partagées par tous les nœuds) ; débit de connexion et de publication compté en base (une attaque par force brute ne se répartit pas sur les nœuds) ; débit de lecture au bord (CDN, proxy) | idem |
| Tâches (doc) | table `jobs`, prise par n'importe quel nœud (`FOR UPDATE SKIP LOCKED` sur Postgres), reprises avec attente | idem, nœuds `--worker` dédiés possibles |
| Téléchargements comptés | agrégés en mémoire par nœud, écrits par lots toutes les 30 s (`downloads_daily`) | idem |
| Cache | index : `ETag` + `Cache-Control: max-age=60` ; archives : `immutable`, un an | idem |

Ce qui rend la montée en charge possible sans réécriture : aucun état utile en mémoire d'un nœud, des archives
immuables nommées par leur version (et vérifiées par leur SHA-256 chez le client), un index statique servi par un
CDN, et le même SQL pour SQLite et Postgres. `deploy/frogpkg/` donne les deux configurations commentées ; rien n'est
déployé (Q4).

## 4. Architecture

```text
Froglet.Packages/   (client et règles communes)  FrogSignatures · FrogDocModel · FrogHttpRegistry (+v2, signatures)
Froglet.Registry/   (exécutable frogpkg, ASP.NET Core)
  Store/      RegistryDb (SQLite | Postgres, un dialecte, migrations), IBlobStore (disque | S3 signé SigV4), StaticMirror, Backups
  Security/   Passwords, Sessions, Csrf, ApiTokens, SecurityHeaders, SafeMarkdown, Html (échappement par défaut)
  Api/        V1 (compatible), V2 (JSON), Discovery
  Web/        pages : accueil, recherche, paquet, version, éditeur, connexion, compte, jetons, clés, docs
  Docs/       DocBuilder (modèle → frog-docs ou rendu interne), LlmsTxt
Tools/FrogCli/      frog doc --json · frog key · frog yank · publication signée
Tests/Froglet.Registry.Tests/   API, pages, sécurité, fuzz semé, bout en bout
```

## 5. Sécurité (classe A) : ce qui est testé avant fusion

Extraction (zip slip, bombes, tailles, doublons, liens), JSON des paquets (fuzz semé), XSS (README, doc, champs du
manifeste), authentification (jetons, portées, expiration, sessions), CSRF, traversées de chemin (`/docs`, archives),
limites de débit, typosquatting, noms réservés, signatures (falsifiée, rejouée, autre clé, absente après clé).
Mutants sur les fichiers de sécurité. Revue indépendante après fusion, sur master (CONSIGNES §5).
