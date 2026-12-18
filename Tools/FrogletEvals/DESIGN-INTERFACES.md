# Interfaces an AI writes well: a plan for `.fletx`, MOSS and LilyFrame

Version 4, 2026-12-17 (section 12 gives the history). Status: draft for the author's approval; nothing of it is
built. It is the interface part of `DESIGN-AI-FIRST.md` (its step P1.9, its trial Q7, its measure D7) and follows
its rules R1 to R8.

## 1. Aim

The author, on 2026-12-17:

- the interfaces an AI writes for him in `.fletx` with LilyFrame are too basic, well below what the same AI
  writes in HTML and CSS, although the markup is HTML tags in the end;
- he wants a plan that makes MOSS and `.fletx` as capable as CSS, and an analysis of the two languages: what in
  them works against a model that has to learn them, whether it can be fixed, or whether the direction must
  change so that the model's quality does not drop;
- LilyFrame's interface core is Rust, and MOSS is being rewritten through Froglet's multi-language mode and
  syntax (`Docs/design/modular-froglet.md`: an included `.moss` file today, a `moss { … }` block in a Froglet file
  described there as not built yet);
- to "plain CSS first", he objects: what becomes of variants, and what happens when someone asks the AI to
  change the screen afterwards?
- the analysis must also cover the multi-platform mode (section 3.4); he asks what models are good at for
  styles (section 3.5) and for an example of each point (appendix A); and he does not say no to a change of a
  language's typing when the loss is small and the gain large.

"As capable as CSS" is five things, and each can be measured:

1. **Saying.** Whatever a style sheet can say, an interface in `.fletx` can say.
2. **Drawing.** What is said is drawn the same in a browser and in LilyFrame's native host.
3. **Knowing.** A model knows what it may write and is told at once when it writes something else. Nothing is
   dropped without a word.
4. **Seeing.** A model sees the screen it made.
5. **Changing.** When a change is asked for afterwards, the model makes it without breaking the rest.

If "as performant as CSS" meant speed: the native host's speed and memory are measured in LilyFrame's own
documents (`docs/rust-ui-layout-speed.md` and others) and are not the subject here.

## 2. What is known

Read on 2026-12-17 in Froglet's `docs/froglet/fletx.md` and in LilyFrame's documents at `origin/main` (c6be8adb).
Nothing was built or run for this plan.

| | In a browser (`frog build --target web`) | Natively (`frog build --lib`) |
|---|---|---|
| Saying, with a `.css` file beside the page | All of CSS: the page links the file as it is | The page and its sheets go to the host's HTML and CSS compiler, in Rust *(not verified by a run)* |
| Saying, in typed MOSS | About a hundred properties (109 definitions in the registry). A style is a named value with variants, states and themes. `grid` is a list of column tracks only | The CSS that MOSS writes goes through the same page compiler in FrogLight. The older C# resolver reports the web-only properties and conditions (LF1201, LF1207) and leaves them out |
| Drawing | The browser | Measured by LilyFrame against Edge 158 on real web pages (`docs/fidelity.md`, 2026-11-24): on the 158 static pages whose boxes could be compared, boxes within 0.5 px, mean 63.6 %, median 75.6 %; of 163 static pages, 22 pass boxes, pixels and text together in the C# host and 15 in FrogLight |
| Knowing | A `style` element is refused (FLET1912); `style={…}` takes a map and its names are not checked. Errors come only from a build: `frog check` and the editors do not take `.fletx` | The page compiler runs "best effort": what it does not draw is laid out some other way. Its cascade keeps a list of what it does not support; whether the page's author sees it is not verified |
| Seeing | No command. A headless browser is on the agents machine | FrogLight's hot reload already writes a capture (`shot.bmp`); `LilyFrameDesktop --capture` exists |

Other facts:

- **The author's own screens are typed.** In the 28 application `.fletx` files of the repository, 831 `class`
  attributes take a typed style (`class={s.card}`), 176 of them with variants, and 5 take plain text. Almost all
  are in his two applications: the registry's pages (537) and the project window (286). The 17 `.moss` files,
  the site's pages and test files among them, hold 4,290 lines: 395 styles, 96 variants, 21 combinations. One
  is a rich screen: the project window, 1,177 lines (`Tools/ProjectWindow/styles/project.moss`).
- **Typed MOSS against one hand-written sheet.** LilyFrame's `docs/moss-scalpel-gap.md` reads the style sheet of
  the Scalpel inspector (837 lines, 564 rules, 1,843 declarations). Since 2026-12-03 every one of its
  declarations compiles in typed MOSS. What still has no form: a selector that only scopes (133 rules, and 57
  that reach an element by its tag), the direct-child relation (18 rules), lists of selectors (46 rules). Page
  rules, `when in` an ancestor, structural and attribute conditions and pseudo-elements exist.
- **Plain CSS and MOSS in one page.** MOSS writes its CSS in cascade layers. LilyFrame's `docs/moss.md`: "CSS
  outside every layer wins over all layered CSS, whatever its specificity", and "do not put one style's classes
  from an unlayered sheet and another's from a layered sheet on the same element". The page base gives every
  element `position: relative`. Froglet's build links an application's plain sheet as it is, outside every layer
  (`Froglet/Compilation/FletPage.cs`, which is C# and frozen).
- **Plain CSS natively.** The same document says that standard CSS in the native FrogLight "is a requested
  future goal", "not implemented or guaranteed"; `docs/fidelity.md` measures the native host on ordinary HTML and CSS pages; `fletx.md` says an
  application's page links the `.css` files beside it. Plausible, then, that a plain sheet of a `.fletx`
  application is drawn natively. Nobody has run it for this plan.
- **No kit of components** in Froglet's packages. **Nothing to imitate, nothing measured**: none of the 402
  usage examples holds a `.fletx` file, and no task of the evaluation suites asks for a screen.

Not known: which CSS a model reaches for when asked for a rich screen; how much of it the native host draws;
how a model's screen holds when changes are asked for; what the rewrite of MOSS already changes of section 3.2.

## 3. The two languages against what a model already knows

A model has read a great deal of HTML, CSS and JSX, and nothing of `.fletx` or MOSS. Wherever one of the two
looks like what it knows and behaves otherwise, it writes its habit. Each difference below is of one kind:
**refused** (an error with a code: it costs a round, and a good message ends it), **gap** (refused, and nothing
says the same thing), **trap** (accepted, and means something else), **silent** (accepted, and nothing happens).
Traps and silent cases are the ones that lower quality, because nothing tells the model.

Counts are lines in the logs of the author's agents: for `.fletx`, among the 21,642 error lines of Froglet
(general plan, section 2.2); for MOSS, among 662 error lines of its own (codes `LF…`), found in 36 session
files. They count errors: a trap, a silent case and a poor screen leave none. Some of what was refused then is
accepted since.

### 3.1 `.fletx`

| What a model writes by habit | What `.fletx` does | Kind | In the logs | The fix |
|---|---|---|---|---|
| `className=` | Refused (FLET1920, which also covers an attribute the element does not have) | Refused | 85 lines | `frog fix` rewrites it; the message names `class` |
| A `style` element in the markup; `script`, `link` | Refused (FLET1912) | Refused | 46 lines | The message says where styles go; a `moss { … }` block in the file (decision I-4) |
| `{cond && <X/>}`, a `Bool` or an untyped `var` in a hole | Refused (FLET1922) | Refused | 114 lines | The message names `{if (c) a}` and the typed `var` |
| `<>…</>` | Refused (FLET1910) | Gap | 2 lines | Accept a fragment: the document already lists it as a limit |
| `onClick={() => …}` | A listener says its whole type and takes the event; an assignment needs a block (FLET1933) | Refused | Not counted | The message shows the listener's form; examples |
| `useState` and a setter | `state count = 0;` then `count += 1;` | Own construct, simpler | Not counted | The text and the examples |
| A value computed in the component's body: `var shown = items.filter(…)` | A component's function runs once, with no observer: the value never changes again. It must be a `derived` | Silent | Leaves no error | A check: a plain variable computed from a state and shown in a hole |
| `onChange` on a text field | The name after `on`, in lower case, is the DOM's event: `change` comes when the field is left, not at each key as in React | Trap | Leaves no error | The text; a hint naming `onInput` |
| `onDoubleClick` | By the same rule it listens for `doubleclick`, which no element sends (the DOM's is `dblclick`). By the document's rule: not run | Silent | Leaves no error | Event names checked against the DOM's, with the nearest one |
| `style={{…}}` | `style={…}` takes a map; a name that does not exist draws nothing | Silent | Leaves no error | Check the names (P3.10 of the general plan) |
| A store's list changed in place | The page is not drawn again until `touchName()` is called. For a `state` list the document does not say: to check | Silent | Leaves no error | A check that finds a store field changed in place with no `touch` after it |
| `include "app.moss"` with a `frog` built without LilyFrame | Refused (FLET1280): no style can be included at all | Environment | 101 lines | No `frog` without MOSS reaches an agent or a user |
| Asking the checker before building | `frog check` does not take `.fletx` | Slow answer | – | P3.10 |

Reading. `.fletx` looks like JSX: tags, holes, components as functions, `onClick`. Of the thirteen differences,
five are refused with a code (one of them a gap), one is the environment, one is a construct of its own and one
a slow answer. Those are few in the logs: about 400 lines carry a markup code (FLET19xx)
when about 2,000 name a `.fletx` file, so most errors in a `.fletx` file are errors of Froglet itself. The other
five are silent or traps, and they all come from one place: `.fletx` looks like React and does not work like it.
A component runs once and only what reads a state is rewritten; a model that writes a React component gets a
screen that looks right and does not update, and no error count can see it.

So far nothing found asks for a change of what `.fletx` is: each case has a check or a message. Both belong to
the compiler, which is frozen in C#: they come with the compiler written in Froglet (checkpoint 2 of the general
plan), and until then the text for agents carries them. And the verdict holds only if the checks catch the cases. Q7 runs each screen through scripted clicks and typing to see it. If
models keep writing components that do not update after the checks exist, the choice is no longer a message: it
is the reactive model itself, and it goes to the author.

### 3.2 Typed MOSS

MOSS looks like CSS (braces, `property: value`, `:hover`, `@keyframes`) and is another language: a style is a
named value with typed variants; there is no cascade between styles.

| What a model writes by habit | What typed MOSS does | Kind | In the logs | The fix |
|---|---|---|---|---|
| `border-radius`, `flex-direction`, `justify-content`, `align-items`, `box-shadow` | Refused as unknown (LF1101): MOSS has its own short names, `radius`, `direction`, `wrap`, `justify`, `align`, `shrink`, `shadow`. The repository's files use only those (`radius` 99 times, `border-radius` never) | Refused | 248 lines: `flex-direction` 78, `align-items` 47, `border-radius` 40, `box-shadow` 33, `flex-wrap` 31, `justify-content` 11, `flex-shrink` 8 | The CSS name is the name; the short one is refused with a fix that rewrites it (one spelling, I6: today a camelCase form is accepted too) |
| `direction: rtl` | `direction` is `flex-direction`, of which `rtl` is not a value | Refused, with a message about another property (read, not run) | Not counted | The CSS word keeps its CSS meaning (I1). Old files fail loudly: the values do not overlap |
| `:focus`, `:focus-visible` | `:focus` is CSS's `:focus-visible`, which is itself refused (LF1014); CSS's `:focus` is written `:focused` | Trap, and refused | 12 lines for `:focus-visible` | The same. Old files must be rewritten in one go: otherwise they gain a focus ring on a click, silently |
| `font: 600 13px/1.4 Inter`, `grid-column: 1 / -1`, `border-radius: 8px / 4px` | `/` is a division | Trap, or refused | Not counted | The slash means what CSS means wherever CSS has one |
| `@media (min-width: 768px)`: "from this width up" | A named breakpoint is a range: `@medium` applies from 768 px up to the next breakpoint and stops there | Silent | Leaves no error | Say it in the form: a range and a floor are written differently; `@media (…)` keeps its CSS meaning |
| "A hovered item reacts, selected or not" | A variant wins over the base's `:hover` whatever the condition: a selected item stops reacting unless the variant says its own `:hover` again | Silent | Leaves no error | A check: a variant that sets a property the base sets under a state, without that state |
| A plain `.css` file beside a `.moss` file, for the same elements | The plain sheet is outside MOSS's layers and wins over every variant and state, whatever the selector | Silent | Leaves no error | Today, by hand: the text tells agents to write a plain sheet inside `@layer lf-page { … }`. The build does it once `frog` is written in Froglet (the page writer is frozen C#) |
| `.card .title { }`, `a > b`, `a, b { }` | A style is not a selector. Page rules, `when in` an ancestor and conditions exist; scoping by a selector, `>` and lists do not | Another way of thinking | Not counted | The text presents a style as a recipe (a base, variants, combinations), a shape models know from component libraries |
| `var(--space-md)`, `color-mix()`, `radial-gradient()` | A token by its name, `space.md`; `var(x)` is a value set at run time; few functions | Refused | 20 lines of an unknown function, 14 of them `color-mix()` | CSS's functions are accepted as CSS's |
| `grid-column`, `object-fit`, `background-size`, `font-feature-settings` | Not in the registry | Gap | About 140 lines over some 25 names: grid 27 (13 of them `grid-template-columns`, which the registry has under the name `grid`: a rename), `object-fit` 15, `font-feature-settings` 15, `stroke-dashoffset` 12, `background-size` 10 | A CSS property is accepted even when the registry does not know it (decision I-8) |
| `:hover { :last-child { } }` | A fixed order of nesting | Refused | 3 lines | The message gives the order |

**Where the errors are.** Of the 662 lines, 569 (86 %) are about what is written inside a block: a property
(453), a value (96), a function (20). Variants and combinations: 7 lines (1 %). The outer syntax (a form, a
nesting): 15 lines (2 %). The other 71: a state (14), a themed token (12), and smaller codes about tokens, units
and characters. So the errors are counted inside blocks. Whether the typed shell costs a model anything, the
logs cannot say: these agents mostly edited files whose styles and variants already existed, and a feature a
model avoids leaves no line. Q7 says it, by tagging each defect of its MOSS arm as shell or inside.

What is good for a model and must be kept: every diagnostic has a stable code, a place, an explanation and, where
it is mechanical, a fix; a style, a variant or a token that does not exist does not compile; precedence is stated
by the language and not computed from specificity.

### 3.3 Plain CSS alone: what it would lose

The author's two objections to "plain CSS first" hold.

- **Variants.** In plain CSS a variant is a class name put together as text
  (`class={"item" + (selected ? " selected" : "")}`). Nothing checks that the class exists, that the option is
  one of the allowed ones, or that a combination was thought of; a wrong name draws nothing and says nothing. In
  MOSS, `s.item(selected: it.selected, size: ItemSize.small)` does not compile if a name or a value is wrong. His
  own applications use this 176 times.
- **Changes asked for afterwards.** In plain CSS a rule reaches whatever its selector matches, in any file: a
  change for one screen moves another, and nothing says which. A model asked to change something tends to add a
  rule that wins rather than edit the one that exists, and the sheet grows until nobody can change it safely. In
  MOSS a style is a named value used by name: removing or renaming a style or a variant stops the build at every
  use, which gives the model the list of places to update, and a style has no effect at a distance (page rules and tokens have one, and are meant to).
- **Mixing the two as they are today** makes it worse: the plain sheet silently wins over every variant
  (section 3.2).

So the verdict of version 1 ("CSS first, MOSS as a layer on top") is withdrawn. MOSS does not need to be
replaced, and it must stay the door for anything that has variants or is used in more than one place. What must
change is what a model meets **inside** a style: CSS, with CSS's names, values and meanings.

### 3.4 Platforms, forms of device and themes

MOSS has blocks for the system (`@windows`, `@macos`, `@linux`, `@android`, `@ios`), the form of the device
(`@mobile`, `@tablet`, `@desktop`), the target (`@web`, `@native`) and the theme (`@dark`, `@light`). `.fletx`
has files that replace a component by form (`Item.mobile.fletx`, with the same contract or it does not compile,
FLET1935) or by target (`name.native.fletx`). CSS has nothing like it: one more reason to keep MOSS.

For a model it is a feature it does not know (kind E of the general plan). It writes one desktop screen with
`@media` by width; the screen is not adapted to a phone, and no error says so. The repository gives almost
nothing to imitate: one `@mobile`, one `@android`, one `@macos` and one `@native` in its 17 `.moss` files, and
one `.mobile.fletx` example.

Three traps. `@windows` selects FrogLight on Windows, not a browser on Windows: a browser is `@web`. `@mobile` is
the form of the device as the host names it, not a narrow width, which is a breakpoint. And when two blocks
apply and set the same property, a fixed order decides, not the order written as in CSS: on an Android phone
`@mobile` wins over `@android`.

No conflict with approach D: these names do not exist on the web and stay MOSS's. The remedy is not in the
language: examples that carry a phone and a desktop form (U1.3), captures per form and per theme (U1.2), and
screens in Q7 that ask for both.

### 3.5 What models are good at, for styles

No study was found that compares, for a model, plain CSS with another way of styling. What follows is what the
makers of datasets and tools did, and the reasons they give; it was read in summaries, not measured here.

- A dataset made to train models that write a page from its picture moved, in its second version, from a
  separate CSS block to utility classes written in the markup, "to streamline the code"
  ([WebSight](https://huggingface.co/blog/websight), [its report](https://arxiv.org/abs/2403.09029)).
- Tools that generate interfaces commonly write utility classes with a kit of components copied into the
  project. The reasons given: the style is in the same place as the markup; each class does one thing, with no
  cascade; the vocabulary is a small scale of sizes and colours; the kit's source is in the project, where the
  model reads it before writing
  ([an analyst's note](https://redmonk.com/kholterhoff/?p=331),
  [a developer's article](https://dev.to/marcus_reynolds_96/why-llms-are-addicted-to-tailwind-and-how-to-feed-the-addiction-in-react-native-4g72),
  [a vendor's article](https://cerebras.ai/blog/generating-beautiful-uis)).
- Their known weakness: a class name is text and nothing checks it. In one comparison, models that knew an older
  version wrote classes that styled nothing
  ([a comparison of seven models](https://dev.to/kilocode/gemini-3-pro-preview-vs-6-ai-models-ui-dashboard-design-2epa)).

Read against MOSS and `.fletx`:

| What helps a model | MOSS and `.fletx` today | In this plan |
|---|---|---|
| No cascade: a style acts where it is used | Yes | Kept |
| Components with named variants | Yes: `variant` and `when` are what those kits call variants and combinations, and here a wrong name does not compile | Kept; a kit is lane 5 |
| The style in the same place as the markup | No: a separate `.moss` file; a `style` element is refused | U5.3 (decision I-4) |
| A small default scale of sizes and colours | No: each project writes its own tokens, and a screen written from nothing has none | U5.1 |
| A kit whose source is in the project | No | U5.2 |
| CSS's own words for a property | Partly: the most used properties have short names of MOSS's own (`radius`, `direction`, `align`); the others keep CSS's | U2.3 |

So models are not good at CSS as such: they are good at styles that are local, that sit beside the markup, that
draw from a small scale, and that come with components to compose. MOSS already has the first and the
components' shape; this plan adds the rest, lane 5.

## 4. Rules, beside R1 to R8

| | Rule | Guards against |
|---|---|---|
| I1 | The web is the standard. A tag, a property, a selector or a value that exists on the web means what it means there, or is refused | A second meaning of CSS |
| I2 | Nothing is dropped without a word. What a target cannot draw is reported with the file, the line and the nearest form it does draw | A poor screen and no error |
| I3 | Knowing CSS is enough for the inside of a style. The typed shell (a style's name, its variants, its tokens) is the only thing to learn, and one page teaches it | A model pushed through a second CSS it has never seen |
| I4 | A table of what is accepted is generated from the registries and the tests, never written by hand | A table that lies after a month |
| I5 | Each of the five things has its number (section 7). Work is ordered by those numbers and by the CSS models really write | Chasing all of CSS |
| I6 | One source of styles per element, and one spelling per property | Two dialects living side by side for ever |

## 5. Approaches

- **A. Typed MOSS as it is, grown until its registry holds all of CSS.** It keeps the typed variants. But its
  inside stays a second CSS with its own names and meanings, and its registry runs after CSS for ever.
- **B. CSS alone, MOSS retired.** Models know it. It loses the checked variants and the safety of a change
  (section 3.3), which the author's own screens rely on.
- **C. Plain CSS first, MOSS as a typed layer on top** (version 1). Two sources of styles in every project; the
  plain sheet wins over every variant; a model offered both picks the one it knows and the variants go unchecked.
  Withdrawn.
- **D. MOSS around, CSS inside.** Recommended. The shell stays: named styles, typed variants, combinations,
  tokens, themes, used by name from `.fletx`. Inside a block, a model writes CSS as it knows it: CSS's property
  names, values, functions, pseudo-classes and `@media`, each with its CSS meaning. What a block matches is CSS's;
  which declaration wins stays MOSS's stated order (the base, then variants, then combinations), so a variant
  still hides the base's `:hover`, which U2.4 checks. Where `@media` may be written inside a style is for the
  rewrite to settle: today a state may not hold a breakpoint. A property the registry does
  not know is still CSS: it goes to the browser as written, and the native host says so if it does not draw it;
  a name that is not a CSS property at all is refused with the nearest one. A plain `.css` file stays possible
  for the page and for a sheet that comes from elsewhere, in the lowest layer (written there by hand until `frog`
  is written in Froglet). With MOSS being rewritten as a
  Froglet syntax, this is a list of requirements for that rewrite, not a second piece of work. It is decision
  I-1.

What D costs: the shell must still be learned; inside one block two behaviours live together (a property the
registry knows is checked for its value, one passed through is checked for its name only), and the diagnostics
must make the difference visible; a list of CSS's property names must be kept; the 4,290 lines that exist are
rewritten once; natively a passed-through property is reported only once U2.2 exists.

What would overturn it, in Q7: a MOSS arm whose errors and defects are mostly of the shell; or, on the
rewritten MOSS, a MOSS arm clearly below the plain CSS arm on the first version and no better on the changes.
Approach D then goes back to the author with the figures.

## 6. The work

Each step names its repository. The changes to MOSS are requirements for its rewrite in Froglet.

**Lane 0: one probe, as soon as he says yes; lane 1 does not wait for it.**

- **U0** (with the author's yes; half a session). One small `.fletx` application styled twice, once with a plain
  `.css` file and once with typed MOSS, built for the native host and captured in FrogLight on the author's PC (FrogLight needs a screen and a graphics
  card, which the agents machine has not), with the list of what the page compiler did not draw. It says whether the two are drawn the same natively, and whether a plain
  sheet reaches the host at all.

**Lane 1: now, in Froglet's repository, with no change to a compiler.**

- **U1.1 The text for agents** (part of P1.3 and of the pack). Typed MOSS in one page, as recipes; the list of
  section 3's traps and silent cases as they are today, each with what to write; one source of styles per
  element; what is only sure in a browser until the native host says what it does not draw. Cost: 1 session.
- **U1.2 A picture of the screen, and a `frog` that has MOSS.** A script that builds the page for the web, plays
  a few scripted actions (the pointer over an item, a click, text typed, three widths) and captures each state
  with the headless browser, per form of device and per theme; then the same through the native host's own
  capture, on the author's PC. Before it, the `frog` of the
  agents machine is built with LilyFrame's MOSS compiler. Cost: 2 sessions.
- **U1.4 The baseline: Q7** (with the author's yes; 24 runs). Six screens, two of them asked for a phone and for a desktop, each written by the same model in four ways: the
  web as the model likes it (it may use a class library and a kit); `.fletx` with today's document and no word
  on styles; `.fletx` told to style in plain CSS; `.fletx` told to style in typed MOSS. Every arm
  gets a page of text of the same length, the same number of builds allowed, and the same scripted actions. Then
  the same session is asked for three changes: a new variant or state, a new look for something used in several
  places, a removal. In the MOSS arm each error and each defect is tagged shell (a style, a variant, a
  combination, a token) or inside (a property, a value, a state). The HTML and CSS answers also give the **demand list**: the CSS properties, selectors and
  rules a model reaches for, counted. Six screens show a large gap, not a small one.
- **U1.3 Ten rich screens with their styles**, after the baseline, as examples and as starting points. Cut from
  real applications first (the project window, `Froglet.Registry/Web/Ui`, the author's own). Each builds, is
  captured, and is accepted by the author's eye: R6 for a screen. None is one of Q7's six. Cost: 4 sessions.

**Lane 2: knowing.**

- **U2.1 The table of what is accepted** (LilyFrame, then Froglet's pack). One row per CSS property, selector
  form and rule; one column for typed MOSS, from its registry; one for the native host, from its page compiler's
  own lists and tests. Stop: if the native compiler has nothing to generate from, the first job is to give it a
  list, not to write the table by hand (I4). Cost: 3 sessions.
- **U2.2 The native host says what it does not draw** (LilyFrame, Rust). Its cascade already keeps a list of
  what it does not support. The step is to bring that list to the author of the page as diagnostics, each with a
  code, the file, the line and the nearest accepted form (I2), without refusing the whole page. Cost: 3 sessions.
- **U2.3 Requirements for the rewrite of MOSS** (decisions I-7 and I-8): the inside of a style is CSS.
  - The CSS name is the name of a property; the short name is refused with a fix. That alone answers 248 of the
    662 error lines.
  - `:focus`, `direction` and the slash take their CSS meaning; a breakpoint's form says whether it is a range
    or a floor.
  - CSS's functions and `@media (…)` are accepted with their CSS meaning.
  - A CSS property the registry does not know is passed through and reported natively; a name that is no CSS
    property is refused.
  - The files that exist are rewritten once by a tool, and each rewriting is proved by the CSS written before
    and after being the same, byte for byte. Generated files are fixed in their generator.
- **U2.4 The silent cases become checks**: a variant that hides the base's state; a plain sheet and a typed
  style on the same element (MOSS, in its rewrite); a plain variable computed from a state and shown; an event
  name the DOM does not have; a store field changed in place with no `touch` (`.fletx`: in the compiler written
  in Froglet, after checkpoint 2 of the general plan; until then in the text for agents).
  Each must be certain, or it is not added. Cost: 3 sessions.
- **U2.5 The messages name the form to write**, for each refused habit of section 3: MOSS's in its rewrite;
  `.fletx`'s after checkpoint 2, and until then in the text for agents.
- **U2.6 `frog check` takes a `.fletx` file** and checks the names in `style={…}` (P3.10 of the general plan);
  the language server then knows `.fletx`.

**Lane 3: saying.**

- **U3.1 Measure on a corpus**, not on one sheet: Q7's HTML and CSS answers, the ten rich screens, the Scalpel
  sheet, the author's applications. The share of declarations and of rules that MOSS says. Cost: 2 sessions.
- **U3.2 The registry grows by demand**, for what must be checked for its value or drawn natively. The logs give
  a first list: grid (columns, rows, placement), `object-fit`, `font-feature-settings`, `background-size`,
  `stroke-dashoffset`, `color-mix()`.
- **U3.3 A converter from CSS to MOSS**, parked until Q7. It would turn a hand-written sheet into styles,
  variants and `when in`, and list what has no form. Stop: under 80 % of the corpus's rules converted, it is
  dropped.

**Lane 4: drawing, in the native host.** LilyFrame's road, with its own benches; this plan does not plan it
again. It adds three things:

- a corpus of **application screens** in the fidelity bench (Q7's answers, the ten rich screens, the author's
  applications): the pages measured today are web sites;
- the **order**: what the demand list shows models use and the host does not draw comes first;
- the **aim** (decision I-3): every screen of the application corpus passes boxes, pixels and text natively. Not
  the web: the scope is the screens of applications, and a screen outside it is reported, not chased.

**Lane 5: what makes a screen look designed at the first try** (decision I-5; section 3.5).

- **U5.1 A default scale of tokens**, shipped with the language: spacing, sizes of text, radii, shadows, a
  neutral palette and one accent, in light and dark. A screen written from nothing then draws from a scale
  instead of inventing each value. Cost: 2 sessions. Judged by six runs of its own: Q7's MOSS arm with the scale,
  against the same arm without it (step 6 of section 8); asked for separately.
- **U5.2 A kit of components**, parked until Q7: a small kit in `.fletx` and MOSS (button, field, select,
  dialog, tabs, table, list, menu, toast, card), its source in the project where a model reads it, each with
  its picture in the pack. A model then composes a rich screen instead of styling one from nothing. Cost:
  about 10 sessions.
- **U5.3 A component in one file** (asked by the author; decision I-4): the `style name = moss { … }` block of
  `Docs/design/modular-froglet.md`, allowed in a `.fletx` file, so that a component's markup, state and styles
  are one file, read and written in one go. An included `.moss` file stays for what is shared: tokens,
  breakpoints, page rules, the kit. It needs two things that do not exist: the compiler written in Froglet as
  the one in use (checkpoint 2 of the general plan), and the embedded blocks of the language workbench, which
  the design note lists as step 5 of its build order, not built. So it comes after both, and not with the
  rewrite of MOSS; no C# is changed. Open: how a style with variants declared in the file is called (appendix
  A writes `button(quiet: …)`); how a block sees the tokens of an included file; what an editor shows inside
  the block; and what happens where the host refuses the permission a MOSS block needs (the note makes MOSS a
  provided language, which a host can refuse: the same kind of failure as FLET1280). Cost: not estimated.
  Judged as U5.1, by six runs of its own.
- **U5.4 An included CSS file and an included HTML file** (asked and decided by the author on 2026-12-17;
  decision I-9): the include that reads `.json`, `.toml`, `.yaml` and `.moss` also reads `.css` and `.html`, in
  the compiler written in Froglet only. Both files stay what a browser opens as they are; nothing is added to
  their syntax.
  - `include "app.css" as css;` gives one typed value per class: `class={css.card}`. A class met only beside
    another one on the same element is a yes/no variant of it (`.badge.strong` gives
    `css.badge(strong: true)`); an attribute selector on a `data-` attribute is a choice
    (`.badge[data-tone="green"]` and `[data-tone="amber"]` give `css.badge(tone: BadgeTone.green)`). A name the
    file does not have is refused at compile time, with the nearest names. The values of properties are not
    checked (as in decision I-8). The file is served as written: no class is renamed, so that `class="card"` in
    an included HTML file means the same class; a class that two included files define is reported.
  - `include "counter.html" as page;` on a whole page gives one typed handle per `id`:
    `page.more.onClick(…)`, `page.line.text = "…"`. An `id` the page does not have is refused at compile time.
    `frog build --target web` writes the page with the program's script added: the page exists already, so
    this does not wait for the page writer of `.fletx`.
  - The same include on a fragment (one root element, no `<html>`) gives a component for a `.fletx` file: each
    named `<slot>` and each `data-` attribute of the root is a parameter
    (`<Badge label="Ready" tone="green" />`), and a parameter whose values an included CSS file lists is
    checked against them. No hole, loop or condition in the HTML: that is what `.fletx` is for. It is checked
    now, and drawn when the page writer of `.fletx` exists in Froglet.
  - Not decided: which of this and MOSS a new project starts with. The screens trial (the same eight screens
    written as `.fletx` with MOSS and as one HTML file) measures it first. The text for agents gives one rule
    for choosing, so that two ways do not cost a model a choice.

## 7. Measures

| | Measure | Today |
|---|---|---|
| U-S | Saying: the share of the corpus's declarations and rules that MOSS says | One sheet: every declaration, not every selector. Corpus: not measured |
| U-D | Drawing: the application screens that pass boxes, pixels and text natively | Not measured. On web sites: 22 of 163 |
| U-K | Knowing: of what a target does not draw in the corpus, the share that is reported; and the traps and silent cases of section 3 still open | The share: not measured. Open: 6 traps and 7 silent cases |
| U-V | Seeing: the time from a saved file to a picture, and to an error | Not measured |
| U-C | Changing: of three changes asked for, how many are done, how many break something else, in how many builds | Not measured |
| D7 | The model's result: required elements and states present and working under the scripted actions; how often two judges who do not know which is which prefer one arm's screen to another's | Not measured |

## 8. Order and stops

1. U0, when he says yes (decision I-6): what the native host does with a plain sheet and with MOSS. Lane 1 does
   not wait for it.
2. U1.2: an agent has MOSS and sees its screen, states, forms and themes included.
3. U1.1: the text, with the traps as they are.
4. U1.4: the baseline, the changes, the demand list.
5. U2.3 and the MOSS part of U2.4 and U2.5, handed to the rewrite of MOSS; U2.2.
6. Q7 again on the rewritten MOSS (6 runs), with styles in an included file and no default scale, so that only
   the rewrite differs from the baseline; then U1.3, U2.1, U3.1 and lane 4 by the demand list.
7. U5.1, judged by its six runs against step 6's.
8. After checkpoint 2 of the general plan: the `.fletx` part of U2.4 and U2.5, U2.6, and plain sheets layered
   by the build. By demand: U3.2. Parked until Q7: U3.3 and U5.2.
9. After checkpoint 2, and once the language workbench has embedded blocks: U5.3, judged by its six runs.

Stops. If the MOSS arm's defects are mostly of the shell, or if on the rewritten MOSS it is clearly below the
plain CSS arm on the first version and no better on the changes, approach D goes back to the author with the
figures. If the MOSS arm shows no large gap on the first version and does better on the changes, approach D is
confirmed and the converter of U3.3 is dropped. Q7 is captured in a browser: what is only native is for U0 and
lane 4 to say. If U0 shows the two are drawn the same natively, the native column of U2.1 is one column. Six
screens run once show a large difference, not a small one.

## 9. Decisions for the author

| | Decision | If he does not decide |
|---|---|---|
| I-1 | The direction: D (MOSS around, CSS inside), A, B or C | Lane 1 goes on, since every direction needs it; U0 when I-6 is yes; U2.3 waits |
| I-2 | Where the changes to MOSS land. Said on 2026-12-17: LilyFrame's interface core is Rust, and MOSS is being rewritten as a Froglet syntax. To say still: whether this plan's requirements go into that rewrite now | U2.3 waits; the text for agents lists the traps as they are |
| I-3 | The native aim: every screen of the application corpus | Lane 4 keeps its present order |
| I-4 | A component in one file (U5.3): the `style name = moss { … }` block of `Docs/design/modular-froglet.md` (described there for a `.flet` file, not built yet), allowed in a `.fletx` file. He asked for it on 2026-12-17; it comes after checkpoint 2 and the workbench's embedded blocks; the form of the block stays his to confirm | An included file only |
| I-5 | A default scale of tokens, a kit of components, and their visual language | No scale, no kit |
| I-6 | The probe U0, and Q7's 30 runs (24, then 6). The six runs of U5.1 and the six of U5.3 are asked for apart, when their turn comes | No baseline: the directions are argued, not measured |
| I-7 | MOSS under I1: CSS's names, `:focus`, `direction`, the slash, a breakpoint's form; the short names refused; the existing files rewritten once | The traps stay |
| I-8 | A change of typing inside a style: a CSS property the registry does not know is passed through and reported natively, instead of refused. The loss: its value is not checked. The gain: no ceiling, and about 140 of the 662 error lines. He said he does not refuse such a change when the loss is small and the gain large; this plan holds this to be one, and it stays his to confirm | Refused, as today |
| I-9 | An include of a `.css` file and of an `.html` file (U5.4). Decided on 2026-12-17: a page driven by its `id`s and a component by `<slot>`, from the same include, built in the compiler written in Froglet. To say still: which of this and MOSS a new project starts with | Built; a new project starts with MOSS until the trial says otherwise |

## 10. Limits

- Natively, "all of CSS" is not promised: a browser's CSS is the work of large teams over decades, and without a
  web view the native host draws what lane 4 has reached. The aim is the screens of applications.
- A property passed through is not checked for its value.
- Taste is not measured; two judges only compare. Six screens show a large difference only.
- The kits models know by heart are the web's.
- Section 3 comes from reading documents and the repository's files, and from counting errors. It finds where a
  model would stumble; only Q7 says how much that costs, and only with the scripted actions for what is silent.

## 11. Not verified

- That a `.css` file beside a `.fletx` page reaches the native host, and how much of it is drawn (U0).
- The examples of appendix A: written from the documents, none was built or run.
- Section 3.5: read in the summaries a search gave of its sources, not in the sources themselves.
- That `direction: rtl` is refused today: read in the registry, not run.
- What `onDoubleClick` does, and whether a `state` list changed in place is drawn again: both read, not run.
- That the `frog` of the agents machine can be built with LilyFrame's MOSS compiler.
- What typed MOSS answers today to each name the logs show refused (`text-decoration` and `list-style` were
  added since); what it answers to a slash.
- The rewrite of MOSS as a Froglet syntax: not read. What it already settles of section 3.2 is not known.
- The codes FLET1960 to FLET1992, which appear in the logs and in no document read here.
- Every cost: all are guesses in agent sessions.

## 12. History

- **Version 1** (041cdf4e): four things to measure; the analysis of the two languages; approach C, "CSS first,
  MOSS as its typed layer".
- **Review** by an independent reader, the same day: the analysis of `.fletx` missed its silent cases (a
  component runs once, event names, `onChange`); MOSS's breakpoints are ranges and its slash is a division
  everywhere; a plain sheet wins over every MOSS variant; the native host was two things under one word; Q7
  could not see states and gave its arms unequal help. All kept.
- **The author**, the same day: LilyFrame's interface core is Rust; MOSS is being rewritten as a Froglet syntax;
  and plain CSS first would lose the variants and break on later changes. His objection holds (section 3.3):
  approach C is withdrawn for approach D, and "changing" becomes the fifth thing to measure.
- **Version 2** (1f700898).
- **Second review**, the same day: putting a plain sheet in the lowest layer needs the frozen C# page writer (it
  is now done by hand until `frog` is written in Froglet); the `.fletx` checks and messages wait for that
  compiler too; "CSS meaning" in approach D did not say that precedence stays MOSS's; the count of refused
  cases was wrong; Q7 could not tell the shell from the inside; a stop rule could not fire. All kept.
- **The author**, the same day: the multi-platform mode (section 3.4); what models are good at for styles
  (section 3.5, U5.1); an example of each point (appendix A); a change of typing is acceptable when the loss is
  small and the gain large (decision I-8).
- **Version 3** (af1a909a).
- **Third review**: a default scale of tokens given to the MOSS arm alone would have made Q7's second run
  unable to judge approach D (it now has runs of its own, after); an example showed as silent a case that is
  refused (an untyped `var` in a hole, FLET1922); `direction: rtl` is refused, not silent; `linear-gradient`
  is accepted; `grid-template-columns` is a rename; the gain of decision I-8 is about 140 lines, not 160. All
  kept.
- **The author**, the same day: components, styles and all in one file (U5.3, decision I-4).
- **Fourth review**: the component in one file was scheduled before what it needs (the compiler written in
  Froglet and the workbench's embedded blocks); it is now the last step, with a fourth open point, the
  permission a host can refuse. Kept.
- **Fifth review**: fit for approval. Two leftovers closed: the heading of lane 0, and the runs that decision I-6
  does not cover.
- **Version 4**: this one.
- **The author**, the same day, after version 4: an include of a `.css` file and of an `.html` file, a page
  driven by its `id`s and a component by `<slot>` (U5.4, decision I-9). Decided; being built.

## Appendix A. An example of each point

Written from the documents; none was built or run. "Today" is what the documents say happens; "asked" is what
this plan asks for and does not exist.

**A1. CSS's names** (U2.3).

```moss
// What a model writes. Today: four errors LF1101. Asked: accepted.
style card {
    border-radius: 10px
    flex-direction: column
    align-items: center
    box-shadow: 0 2px 8px rgba(0, 0, 0, 0.08)
}

// What compiles today. Asked: each short name is an error with a fix that rewrites it.
style card {
    radius: 10px
    direction: column
    align: center
    shadow: 0 2px 8px rgba(0, 0, 0, 0.08)
}
```

**A2. CSS's meanings** (U2.3).

```moss
style field {
    :focus-visible { outline: 2px solid #3d63dd }   // today: LF1014, unknown state. Asked: accepted
    :focus { border-color: #3d63dd }                // today: means :focus-visible. Asked: CSS's :focus
    font: 600 13px/1.4 Inter                        // today: the slash divides. Asked: CSS's font
    direction: rtl                                  // today: refused as a value of flex-direction. Asked: CSS's
    @md { padding: 24px }                           // today, with md: 761px and lg: 901px: from 761 to 900 px
}                                                   // only, not above. Asked: a form that says range or floor
```

**A3. The change of typing** (decision I-8).

```moss
style hero {
    object-fit: cover                                    // today: LF1101. Asked: passed through, reported natively
    font-feature-settings: "tnum"                        // the same
    background: color-mix(in srgb, #1d6b43 20%, white)   // today: LF1111. Asked: CSS's function
    colour: red                                          // stays refused: not a CSS property; "did you mean color?"
}
```

**A4. A silent case in MOSS, and its check** (U2.4).

```moss
style item {
    :hover { background: #eee }
    variant selected { background: #dde }   // today: a selected item no longer reacts to the pointer, no message
}
// Asked: "variant selected sets background, which the base sets under :hover: say :hover in the variant too".
```

**A5. Why variants stay typed** (section 3.3).

```froglet
// Plain CSS: the class is text. The misspelt name draws nothing and says nothing.
<li class={if (it.selected) "item selectd" else "item"}>{it.name}</li>

// Typed MOSS: the misspelt variant does not compile.
<li class={s.item(selectd: it.selected)}>{it.name}</li>
```

**A6. A change asked for afterwards** (section 3.3). "Remove the compact size."

```froglet
// Plain CSS: the rule .item.compact is deleted; the three screens that still write "item compact" keep
// building and lose their look. Nothing lists them.
// Typed MOSS: the option is removed from `variant size: small | compact | large`; each
// `s.item(size: ItemSize.compact)` stops the build, with its file and its line.
```

**A7. The silent cases of `.fletx`** (section 3.1, U2.4).

```froglet
export fun Counter(): Node {
    state count = 0;
    var double: Int = count * 2;   // today: computed once, never again, no message
                                   // (without `: Int` the hole below is refused, FLET1922)
    derived double2 = count * 2;   // the form that follows `count`
    return <button onClick={fun(e: Event) { count += 1; }}>{count} / {double} / {double2}</button>;
}

<input onChange={save}/>        // today: `change` comes when the field is left, not at each key
<input onInput={save}/>         // at each key
<div onDoubleClick={open}/>     // today, by the document's rule: listens for "doubleclick", which never comes
<div onDblClick={open}/>        // the DOM's name
```

**A8. Platforms and forms** (section 3.4).

```moss
// What a model writes: a width.
style toolbar { height: 40px; @media (max-width: 600px) { height: 48px } }

// What MOSS has, and a model does not know: the device's form, the system, the target.
style toolbar {
    height: 40px
    @android { height: 56px }
    @mobile { height: 48px }      // on an Android phone both apply: a fixed order decides, not the order
                                  // written, and the form wins over the system: 48px
    @native { border-bottom: 0 }
}
```

`Toolbar.mobile.fletx` beside `Toolbar.fletx` replaces the component on a phone, with the same parameters or it
does not compile.

**A9. What models are good at** (section 3.5).

```html
<!-- What a tool that generates interfaces writes: classes in the markup, from a small scale, and a kit. -->
<button class="px-4 py-2 rounded-lg bg-emerald-600 text-white hover:bg-emerald-700">Save</button>
<Button variant="outline" size="sm">Save</Button>
```

```froglet
// The same shape in `.fletx` and MOSS, checked: a wrong variant does not compile.
<button class={s.button(tone: ButtonTone.outline, size: ButtonSize.small)}>Save</button>
```

```moss
// Asked (U5.1): a default scale of tokens, so that a screen written from nothing does not invent each value.
style button {
    padding: space2 space4
    border-radius: radiusLarge
    background: accent
}
```

**A10. A `frog` without MOSS** (U1.2).

```froglet
include "styles/app.moss" as s;   // today, with a frog built without LilyFrame: FLET1280, and no style at all
```

**A11. A plain sheet beside MOSS** (section 3.2).

```css
/* Today: this rule wins over every MOSS variant of the element, whatever the selector. */
.item { background: white; }

/* By hand, until the build does it: in MOSS's lowest layer, where it wins over nothing. */
@layer lf-page { .item { background: white; } }
```

**A12. A component in one file** (U5.3; asked, not built; after checkpoint 2 and the workbench's embedded blocks). The block is the design note's sketch.

```froglet
// Counter.fletx: the style, the state and the markup of one component.
include "styles/tokens.moss" as t;   // what is shared stays in a file: tokens, breakpoints, page rules, the kit

style button = moss {
    padding: 8px 16px;
    border-radius: 8px;
    background: accent;
    &:hover { background: accentStrong; }
    variant quiet { background: transparent; }
};

export fun Counter(): Node {
    state count = 0;
    return <button class={button(quiet: count == 0)} onClick={fun(e: Event) { count += 1; }}>Clicks: {count}</button>;
}
```
