# frog.gpu : `@gpu` au-dessus d'une fonction

`use frog.gpu`, puis `@gpu` au-dessus d'une fonction : son calcul tourne sur le GPU s'il existe, sinon en parallèle
sur tous les cœurs. La bibliothèque native est frog-gpu (`~/src/frog-gpu`, ABI C `fgpu_`), chargée à l'exécution.

```flet
use frog.gpu;

@gpu
fun boxBlur(src: List<Float32>, dst: List<Float32>, w: Int, h: Int, radius: Int) {
    for (p in 0..w * h) {                 // la boucle parallèle : une itération par pixel
        var x = p % w;
        var y = p / w;
        Float32 sum = 0.0;
        var count = 0;
        for (dy in -radius..radius + 1) {
            for (dx in -radius..radius + 1) {
                sum += src[clamp(y + dy, 0, h - 1) * w + clamp(x + dx, 0, w - 1)];
                count += 1;
            }
        }
        dst[p] = sum / Float(count);
    }
}

boxBlur(image, blurred, 512, 512, 2);      // un appel ordinaire
```

Exemple complet : `Examples/Froglet/gpu/blur.flet`.

## La forme

- Le corps d'une fonction `@gpu` est fait de déclarations locales, puis d'**une** boucle `for (i in a..b)`. Cette boucle
  est la boucle parallèle : chaque indice est une itération, et les itérations tournent en même temps. Rien ne suit la
  boucle.
- La fonction garde le sens d'un programme séquentiel :
  - on l'appelle comme toute fonction ;
  - les résultats sont les mêmes sur la VM, sur les cœurs et sur le GPU, à l'arrondi des flottants près ;
  - sans `use frog.gpu`, le corps tourne tel quel.
- Chaque itération écrit ses propres éléments. Une variable déclarée hors de la boucle ne s'écrit pas dedans
  (FLET1929). Deux itérations qui écrivent le même élément d'une liste ne sont pas détectées : le résultat est alors
  celui de l'une d'elles.

## Les options

`@gpu(mode: "auto", minItems: 65536, workgroup: 64)`

| Option | Sens |
|---|---|
| `mode: "auto"` | GPU au-delà de `minItems` éléments : une copie vers le GPU coûte, et en deçà le CPU gagne. Ensuite, les temps par élément mesurés sur les deux paliers, transferts compris, décident. |
| `mode: "gpu"` | Le GPU s'il existe, sinon le CPU. |
| `mode: "cpu"` | Toujours le repli CPU. |
| `mode: "required"` | Le GPU, sinon l'appel échoue (FLET2030). |
| `minItems` | Le seuil du mode auto. |
| `workgroup` | Les invocations par groupe GPU, une puissance de deux de 1 à 1 024. |

La variable `FROG_GPU_MODE` (`auto`, `gpu`, `cpu`, `required`, `vm`) passe avant l'annotation. `vm` fait exécuter le
corps d'origine par la VM : c'est la référence séquentielle des tests.

## Le sous-ensemble GPU

Il est vérifié à la compilation. Chaque refus pointe la ligne et nomme la construction refusée.

- **Permis** :
  - des paramètres `Int`, `Int32`, `UInt32`, `Float32` et `Float` ;
  - des paramètres `Bool` ;
  - des paramètres `List<Int | Int32 | UInt32 | Float32>` et `GpuArray` ;
  - des locales numériques ou booléennes ;
  - `if`, `while`, `for` sur un intervalle (pas constant), `break` et `continue` dans une boucle intérieure ;
  - `continue` au niveau de la boucle parallèle, qui finit l'itération ;
  - l'arithmétique, les comparaisons, `&&`, `||` et `!` ;
  - `sqrt sin cos tan exp log pow abs floor ceil min max clamp`, et les conversions `Int(…)` et `Float(…)`.
- **Refusés** :

  | Code | Refus |
  |---|---|
  | 1920 | forme, `break` ou `return` au niveau parallèle |
  | 1921 | type de paramètre, dont `List<Float>` : écrire `List<Float32>` |
  | 1922 | valeur rendue |
  | 1923 | chaîne |
  | 1924 | allocation (liste, map, objet) |
  | 1925 | appel d'une autre fonction, récursion |
  | 1926 | closure |
  | 1927 | `try`, `throw`, `defer`, acteurs, workers |
  | 1928 | entrée-sortie (`print`…) |
  | 1929 | écriture d'une variable partagée |
  | 1930 | nom, type ou opérateur inconnu, lecture d'une globale |
  | 1931 | argument de `@gpu` invalide |

- **Les nombres** :
  - **CPU** : un `Int` y garde 64 bits et un débordement vérifié, comme sur la VM. Les flottants y sont calculés sur
    32 bits, comme sur le GPU.
  - **GPU** : les entiers y sont sur 32 bits. Une entrée hors de ces bornes fait passer l'appel au CPU (une liste,
    un paramètre ou l'intervalle).

## Les erreurs à l'exécution

Mêmes codes que sur la VM, sur les deux paliers.

- **FLET2031** : un indice hors d'une liste. Le GLSL émis borne lui-même chaque accès, Metal compris.
- **FLET2002** : une division entière par zéro.
- **FLET2003** : un débordement d'entier. Sur le CPU seulement : le GPU calcule modulo 2^32.
- **FLET2030** : `mode: "required"` sans GPU.

## GpuArray : des données qui restent sur le GPU

```flet
var pos = GpuArray(positions);      // List<Float32> → GpuArray
for (t in 0..1000) {
    step(pos, vel, 0.01);           // @gpu fun step(pos: GpuArray, vel: GpuArray, dt: Float32)
}
print(pos.get(0), pos.length);      // relu du GPU au besoin
var back = pos.toList();
pos.release();                      // rend la mémoire du GPU
```

- Un GpuArray a deux copies, et seule celle qu'on a écrite en dernier est à jour.
- L'autre copie n'est recopiée qu'au besoin : un appel sur l'autre palier, ou `get`, `toList`, `set`.
- Une fonction qui reçoit un GpuArray n'a pas de corps pour la VM : un GpuArray ne s'indexe que dans un noyau.

## Pour un hôte

```csharp
GpuRuntime gpu = FrogGpu.Register(builder, new FrogGpuOptions
{
    OnGpuMemory = delta => FrogMemory.AccountAdd(gpuAccount, delta),           // un compte frog-memory
    OnRun = (name, tier, items, time) => blackBox.Record(name, tier, time),   // la boîte noire
});
```

- **La bibliothèque native** : `FROG_GPU_LIBRARY` donne le chemin de `frog_gpu`. Sinon, c'est la recherche
  ordinaire de .NET.
- **Le GPU logiciel** : lavapipe et WARP sont refusés par défaut, parce qu'ils sont plus lents que le repli CPU.
  `AllowSoftwareGpu` les accepte, pour les tests.
- **Le découpage** : frog-gpu coupe chaque calcul en soumissions d'environ 100 ms. Windows réinitialise un GPU
  bloqué environ 2 s.

## Comment c'est fait

- **Le gestionnaire.** Le paquet déclare `@gpu` avec un gestionnaire. Le cœur sait maintenant donner une fonction à un
  gestionnaire (`IFletFunctionLoweringHandler`). Celui de `frog.gpu` fait deux choses :
  - il traduit la fonction en un IR typé, ou rend les diagnostics ;
  - il réécrit le corps en `if (frogGpuRun("<options>", "<source>", args…)) { return }`, suivi du corps d'origine.
- **Le module natif `gpu`.** Il relit la source du noyau une fois, et en tire deux choses du même IR :
  - un délégué .NET, lancé par `Parallel.For` : c'est le repli CPU ;
  - du GLSL 450, que frog-gpu compile en SPIR-V, et en MSL ou HLSL hors de Vulkan.
- **Les tests.** `Tests/Froglet.Gpu.Tests` compare la VM, l'IL typé, le CPU et le GPU (lavapipe sur la VM Linux).
