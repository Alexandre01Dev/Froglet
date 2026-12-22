# DEW: shaders in `.dew` files

DEW ("Declarative Effects Weaver") is a small language for programs that run on the graphics card. You write small
shaders and put them together like components. The compiler merges them into one program for each target.

The design, with the reasons for each choice, is in the site project (`docs/webgl-scene.md`). Runnable files are in
`Examples/Froglet/shaders/`. The compiler is `Tools/FletSelfHost/Dew/`. The native `frog` (the compiler written in
Froglet) reads `.dew` files; the frozen C# frog does not.

## A first shader

```
// noise.dew
/// A soft noise, from 0 to 1.
export shader Noise(p: Vec2, scale: Float = 8.0): Float {
    const q = p * scale
    const i = floor(q)
    const f = fract(q)
    const u = f * f * (3.0 - 2.0 * f)
    const top = mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x)
    const bottom = mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x)
    return mix(top, bottom, u.y)
}
```

With a result type (`: Float`), a shader gives a value and is used inside an expression. Without one, it changes the
surface:

```
export shader Foam(time: Float) {
    pixel {
        const n = Noise(uv + vec2(time * 0.02, 0.0), scale: 40.0)
        color = mix(color, white, smoothstep(0.75, 0.9, n))
    }
}
```

`fun` is a small helper that sees only its parameters. A statement ends with its line; no `;` is needed.

## Putting shaders together

```
export shader Ocean(time: Float) {
    pixel { color = mix(#3af, #024, uv.y) }
    Waves(time: time, strength: 0.08)
    Foam(time: time)
}
```

The parts run in the order they are written. Each one starts from what the part before left.

A parameter of type `shader` is a **slot**: the user of the shader fills it with other shaders. Each slot runs on its own
copy of the surface.

```
export shader Mask(amount: Float, below: shader, above: shader) {
    vertex { position = mix(below.position, above.position, amount) }
    pixel { color = mix(below.color, above.color, amount) }
}

Mask(amount: 0.5) {
    below { Ocean(time: time) }
    above { Terrain(relief: relief) }
}
```

A use may also say how much of it is kept: `opacity: 0.5`, `blend: multiply` (`normal`, `add`, `multiply`, `screen`) and
`mask: Noise(uv)`.

An `effect` changes a picture that is already drawn. It reads any point of it with `picture(uv)`:

```
export effect Dim(amount: Float = 0.5) {
    pixel { color = picture(uv) * amount }
}
```

## What a file holds

`import file.{Name}`, `shader`, `effect`, `fun`, `struct`, `const NAME = value` and `glsl { ... }`. `export` lets other
files and Froglet use a name.

A shader holds, in any order: `vary name: Type`, `attribute name: Type`, `texture name = "file.png"`,
`const name = value`, `vertex { }`, `pixel { }`, uses of other shaders, and `if` or `for` around uses. A `vary`, an
`attribute` or a `texture` stands at the top of the shader or of a slot, never inside an `if` or a `for` (FLET1380).

| Shared value | Vertex | Pixel | Meaning |
|---|---|---|---|
| `position: Vec3` | read, write | | in the object's own space; the camera comes after every part |
| `normal: Vec3` | read, write | read, write | |
| `uv: Vec2` | read, write | read, write | (0, 0) at the top left |
| `color: Color`, `alpha: Float` | | read, write | `alpha` is the fourth part of `color` |
| `roughness`, `metalness: Float`, `glow: Color` | | read, write | for the lights of a scene |
| `world`, `view: Vec3` | | read | the point in the world, the direction to the eye |
| `size`, `pixelAt: Vec2` | `size` | read | the size of the picture, and this pixel from its top left |
| `front: Bool` | | read | is this the front face? |
| `instance`, `vertexNumber: Int` | read | | which instance, which vertex |
| `pointSize: Float` | read, write | | for points, in pixels |

There is no hidden time. A shader that moves takes `time: Float`.

**Types**: `Float`, `Int`, `Bool`, `Vec2`, `Vec3`, `Vec4`, `Color`, `Mat3`, `Mat4`, `Texture`, a `struct`, an array with a
fixed length (`Float[5]`), and `shader` for a slot. An `Int` becomes a `Float` where one is needed.

**Statements**: `const`, `var`, `=` and `+=` and the like, `if` and `else`, `for i in a..b`, `break`, `continue`,
`return`, `discard`, `on`. A value can be chosen with `if (c) a else b`. A `for` needs an end the compiler can see:
`0..8`, or `0..min(n, 8)`. There is no `while` and no recursion, so what is written in DEW always ends. A `glsl` block is
taken as it is.

**Functions**: `sin cos tan asin acos atan pow exp log sqrt abs sign floor ceil round fract mod min max clamp mix step
smoothstep length distance dot cross normalize reflect transpose inverse determinant`, `texture textureLod texelFetch
textureSize`, `dFdx dFdy fwidth` (pixel stage), `picture` (effects). Makers: `vec2 vec3 vec4 mat3 mat4 rgb rgba Float
Int`. Ready values: `PI`, `white`, `black`, `transparent`.

## Targets

A shader is written once. The compiler writes the text for `web` (GLSL ES 3.00), `opengl` (GLSL 3.30), and for `vulkan`,
`metal` and `d3d12`. `d3d11` is a name the language knows, but the engine has no way to draw with it today.

`on` is for the rare case where one target needs something else. Every branch is checked on every build:

```
pixel {
    on metal { color.rgb *= 0.98 } else { color.rgb *= 1.0 }
}
```

Each target gives a limited number of textures and values, and a shader has to fit in all of them. A project that leaves
some out says so in `project.pad`:

```
dew { targets = [vulkan, metal, d3d12] }
```

## GLSL inside DEW

When DEW has no word for something, a stage can hold GLSL. Between the parentheses is what the block changes:

```
shader Grain(strength: Float) {
    pixel glsl(color) {
        float n = fract(sin(dot(uv, vec2(12.9898, 78.233))) * 43758.5453);
        color.rgb += (n - 0.5) * strength;
    }
}
```

The web and OpenGL take that text as it is. The other targets need SPIR-V, which DEW cannot make from GLSL.

## `frog dew`

```
frog dew world.dew                          the shaders and functions of the file
frog dew world.dew World                    the merged GLSL of World, both stages
frog dew world.dew World --target opengl    the text for another target
frog dew world.dew World -o folder          the same, in folder/World.vert and folder/World.frag; for vulkan, metal,
                                            d3d11 and d3d12 the SPIR-V too, in World.vert.spv and World.frag.spv
frog dew world.dew World --slang            the same program as one module of Slang (-o folder: folder/World.slang)
frog dew world.dew --targets                which targets it is right for, its exceptions, its GLSL blocks
```

The text keeps your names, and says which file and line each part comes from. A piece used once is written where it is
used, because a function for each piece takes longer to compile. A piece used twice is a function. When two names meet,
one gets a number: `amount_2`. What nothing reads is left out.

`--slang` is for an engine that reads that language. The module holds the merged program, with `vertexMain` and
`fragmentMain`: the pieces are already merged, so it has no slot to fill. An exception (`on metal`) is chosen by Slang
when it compiles. `on web` and `on opengl` have no target there: their `else` is taken. A `glsl` block, or a `break`
that leaves an exception, is an error. Our tests read this text with a compiler of HLSL, not with Slang's own.

## From Froglet

```froglet
import world.{World};

const world = World(time: 0.0, level: 0.5);
world.time = 1.5;                        // no new program
```

Its class takes the parameters that have no value first, then the others, a texture and an array included: a texture
starts as null, an array empty. Give them by name.

`World` extends `Shader`, of the library `graphic.shader`. That library draws nothing itself: a binding does. It asks for
`passes()`, the programs, which are the same objects each time, and calls `write` for each draw.

GLSL written by hand gives the same `Shader`. What it takes is read from its text:

```froglet
import graphic.shader.{shaderFromGlsl};

const shader = shaderFromGlsl(vertex: myVertexText, pixel: myPixelText);
shader.set("time", 1.5);
shader.setAll("tint", [1.0, 0.5, 0.0, 1.0]);
```

An exported `fun`, or an exported shader that gives a value, is also an ordinary Froglet function: `Noise(Vec2(0.2, 0.4))`.
One that reads a texture or the surface, or that holds a `glsl` block or an `on`, is not. As for a class, the parameters
that have no value come first. An array is a `List`, taken and given. Froglet's Float has 64 bits and a card's 32, so the
last digits differ.

A struct is a class of the module of its own file, as in DEW: `import lamp.{Lamp}`, even for a shader of another file that
takes one.

Froglet sees the names of what is exported, of its parameters and of its fields. So they are no word of Froglet (`class`,
`init`, `use`...), a shader is not named like something of `graphic.shader` (`Program`, `Target`...), and its parameters are
not `passes`, `program` or `write`: FLET1381. What is not exported has any name.

## The rules of an engine

An engine may want every shader another way: a place for an attribute, a binding, colors that keep their alpha apart.
That is never written in a shader. It is written once, in a `.dew` file of its own:

```
// rules.dew
engine frog {
    attribute normal at 3      // position, normal, uv, or the name a shader gives: 0, 1, 2, then 3 and up by default;
                               // two attributes never stand at one place
    parameters at 1            // the binding of the block of parameters: 0 by default
    textures from 4            // the binding of the first texture: 1 by default
    alpha = straight           // multiplied by default
}
```

The project names it, as the file then the engine: `dew { engine = rules.frog }` in `project.pad`. All its shaders
follow, and a page never does. `frog dew world.dew World --engine rules.frog` shows what that gives.

## Errors

They are shown on the `.dew` text. `frog explain FLET1384` says more about one.

| Code | Meaning |
|---|---|
| FLET1380 | the file is not written as DEW reads it |
| FLET1381 | a name DEW does not know here, or one that cannot be used |
| FLET1382 | a value of a type that does not fit |
| FLET1383 | arguments that do not match the parameters |
| FLET1384 | something of one stage is needed in the other |
| FLET1385 | a loop whose end the compiler cannot see |
| FLET1386 | a shader that uses itself |
| FLET1387 | the finished picture, read or changed in the wrong kind of shader |
| FLET1388 | more textures or values than a target gives |
| FLET1389 | a warning: something is written and never seen, or a `texture()` that only some pixels run reads the full size |
