# Interfaces an AI writes well: a plan for `.fletx`, MOSS and LilyFrame

Version 2, 2026-12-17 (section 12 gives the history). Status: draft for the author's approval; nothing of it is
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
  syntax (`Docs/design/modular-froglet.md`: a `moss { … }` block in a Froglet file, or an included `.moss` file);
- to "plain CSS first", he objects: what becomes of variants, and what happens when someone asks the AI to
  change the screen afterwards?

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

- **The author's own screens are typed.** In the application `.fletx` files of the repository, 831 `class`
  attributes take a typed style (`class={s.card}`), 176 of them with variants, and 4 take a plain class name.
  The 17 `.moss` files hold 4,290 lines: 395 styles, 96 variants, 21 combinations. One of them is a rich screen:
  the project window, 1,177 lines (`Tools/ProjectWindow/styles/project.moss`).
- **Typed MOSS against one hand-written sheet.** LilyFrame's `docs/moss-scalpel-gap.md` reads the style sheet of
  the Scalpel inspector (837 lines, 564 rules, 1,843 declarations). Since 2026-12-03 every one of its
  declarations compiles in typed MOSS. What still has no form: a selector that only scopes (133 rules, and 57
  that reach an element by its tag), the direct-child relation (18 rules), lists of selectors (46 rules). Page
  rules, `when in` an ancestor, structural and attribute conditions and pseudo-elements exist.
- **Plain CSS and MOSS in one page.** MOSS writes its CSS in cascade layers. LilyFrame's `docs/moss.md`: "CSS
  outside every layer wins over all layered CSS, whatever its specificity", and "do not put one style's classes
  from an unlayered sheet and another's from a layered sheet on the same element". The page base gives every
  element `position: relative`.
- **Plain CSS natively.** The same document says that standard CSS in the native FrogLight "is a requested
  future goal"; `docs/fidelity.md` measures the native host on ordinary HTML and CSS pages; `fletx.md` says an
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
seven are refused with a code, and those are few in the logs: about 400 lines carry a markup code (FLET19xx)
when about 2,000 name a `.fletx` file, so most errors in a `.fletx` file are errors of Froglet itself. The other
five are silent or traps, and they all come from one place: `.fletx` looks like React and does not work like it.
A component runs once and only what reads a state is rewritten; a model that writes a React component gets a
screen that looks right and does not update, and no error count can see it.

So far nothing found asks for a change of what `.fletx` is: each case has a check or a message. But that verdict
holds only if the checks catch the cases. Q7 runs each screen through scripted clicks and typing to see it. If
models keep writing components that do not update after the checks exist, the choice is no longer a message: it
is the reactive model itself, and it goes to the author.

### 3.2 Typed MOSS

MOSS looks like CSS (braces, `property: value`, `:hover`, `@keyframes`) and is another language: a style is a
named value with typed variants; there is no cascade between styles.

| What a model writes by habit | What typed MOSS does | Kind | In the logs | The fix |
|---|---|---|---|---|
| `border-radius`, `flex-direction`, `justify-content`, `align-items`, `box-shadow` | Refused as unknown (LF1101): MOSS has its own short names, `radius`, `direction`, `justify`, `align`, `shadow`. The repository's files use only those (`radius` 99 times, `border-radius` never) | Refused | 248 lines: `flex-direction` 78, `align-items` 47, `border-radius` 40, `box-shadow` 33, `flex-wrap` 31, `justify-content` 11, `flex-shrink` 8 | The CSS name is the name; the short one is refused with a fix that rewrites it (one spelling, R2) |
| `direction: rtl` | `direction` is `flex-direction` | Trap | Leaves no error | The CSS word keeps its CSS meaning (I1). Old files fail loudly: the values do not overlap |
| `:focus`, `:focus-visible` | `:focus` is CSS's `:focus-visible`, which is itself refused (LF1014); CSS's `:focus` is written `:focused` | Trap, and refused | 12 lines for `:focus-visible` | The same. Old files must be rewritten in one go: otherwise they gain a focus ring on a click, silently |
| `font: 600 13px/1.4 Inter`, `grid-column: 1 / -1`, `border-radius: 8px / 4px` | `/` is a division | Trap, or refused | Not counted | The slash means what CSS means wherever CSS has one |
| `@media (min-width: 768px)`: "from this width up" | A named breakpoint is a range: `@medium` applies from 768 px up to the next breakpoint and stops there | Silent | Leaves no error | Say it in the form: a range and a floor are written differently; `@media (…)` keeps its CSS meaning |
| "A hovered item reacts, selected or not" | A variant wins over the base's `:hover` whatever the condition: a selected item stops reacting unless the variant says its own `:hover` again | Silent | Leaves no error | A check: a variant that sets a property the base sets under a state, without that state |
| A plain `.css` file beside a `.moss` file, for the same elements | The plain sheet is outside MOSS's layers and wins over every variant and state, whatever the selector | Silent | Leaves no error | The build puts an application's plain sheets in the lowest layer |
| `.card .title { }`, `a > b`, `a, b { }` | A style is not a selector. Page rules, `when in` an ancestor and conditions exist; scoping by a selector, `>` and lists do not | Another way of thinking | Not counted | The text presents a style as a recipe (a base, variants, combinations), a shape models know from component libraries |
| `var(--space-md)`, `color-mix()`, a gradient | A token by its name, `space.md`; `var(x)` is a value set at run time; few functions | Refused | 20 lines of an unknown function, 14 of them `color-mix()` | CSS's functions are accepted as CSS's |
| `grid-template-columns`, `grid-column`, `object-fit`, `background-size`, `font-feature-settings` | Not in the registry | Gap | About 140 lines over some 25 names: grid 27, `object-fit` 15, `font-feature-settings` 15, `stroke-dashoffset` 12, `background-size` 10 | A CSS property is accepted even when the registry does not know it (decision I-8) |
| `:hover { :last-child { } }` | A fixed order of nesting | Refused | 3 lines | The message gives the order |

**Where the errors are.** Of the 662 lines, 569 (86 %) are about what is written inside a block: a property
(453), a value (96), a function (20). Variants and combinations: 7 lines (1 %). The outer syntax (a form, a
nesting): 15 lines (2 %). With the caution that a feature a model avoids leaves no error, the logs say that the
typed shell of MOSS is not what stops a model. The inside is: it looks like CSS and refuses CSS.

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
  use, which gives the model the list of places to update, and a style has no effect at a distance.
- **Mixing the two as they are today** makes it worse: the plain sheet silently wins over every variant
  (section 3.2).

So the verdict of version 1 ("CSS first, MOSS as a layer on top") is withdrawn. MOSS does not need to be
replaced, and it must stay the door for anything that has variants or is used in more than one place. What must
change is what a model meets **inside** a style: CSS, with CSS's names, values and meanings.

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
  names, values, functions, pseudo-classes and `@media`, each with its CSS meaning. A property the registry does
  not know is still CSS: it goes to the browser as written, and the native host says so if it does not draw it;
  a name that is not a CSS property at all is refused with the nearest one. A plain `.css` file stays possible
  for the page and for a sheet that comes from elsewhere, in the lowest layer. With MOSS being rewritten as a
  Froglet syntax, this is a list of requirements for that rewrite, not a second piece of work. It is decision
  I-1.

What D costs: the shell must still be learned (the logs say it is the small part, without proving it); a
property passed through is checked for its name, not for its value; natively it is drawn only as far as the
host goes. What would overturn it: in Q7, a MOSS arm that stays below the plain CSS arm on the first version and
is no better on the changes.

## 6. The work

Each step names its repository. The changes to MOSS are requirements for its rewrite in Froglet.

**Lane 0: one probe before anything else.**

- **U0** (with the author's yes; half a session). One small `.fletx` application styled twice, once with a plain
  `.css` file and once with typed MOSS, built for the native host and captured in FrogLight, with the list of
  what the page compiler did not draw. It says whether the two are drawn the same natively, and whether a plain
  sheet reaches the host at all.

**Lane 1: now, in Froglet's repository, with no change to a compiler.**

- **U1.1 The text for agents** (part of P1.3 and of the pack). Typed MOSS in one page, as recipes; the list of
  section 3's traps and silent cases as they are today, each with what to write; one source of styles per
  element; what is only sure in a browser until the native host says what it does not draw. Cost: 1 session.
- **U1.2 A picture of the screen, and a `frog` that has MOSS.** A script that builds the page for the web, plays
  a few scripted actions (the pointer over an item, a click, text typed, three widths) and captures each state
  with the headless browser; then the same through the native host's own capture. Before it, the `frog` of the
  agents machine is built with LilyFrame's MOSS compiler. Cost: 2 sessions.
- **U1.4 The baseline: Q7** (with the author's yes; 24 runs). Six screens, each written by the same model in
  four ways: HTML and CSS; `.fletx` as things are; `.fletx` with plain CSS; `.fletx` with typed MOSS. Every arm
  gets a page of text of the same length, the same number of builds allowed, and the same scripted actions. Then
  the same session is asked for three changes: a new variant or state, a new look for something used in several
  places, a removal. The HTML and CSS answers also give the **demand list**: the CSS properties, selectors and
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
  style on the same element (MOSS); a plain variable computed from a state and shown; an event name the DOM does
  not have; a store field changed in place with no `touch` (Froglet, after checkpoint 2 of the general plan).
  Each must be certain, or it is not added. Cost: 3 sessions.
- **U2.5 The messages name the form to write**, for each refused habit of section 3.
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

**Lane 5: a kit of components**, parked until Q7 (decision I-5). A small kit in `.fletx` and MOSS (button,
field, select, dialog, tabs, table, list, menu, toast, card), each with its picture in the pack. A model then
composes a rich screen instead of styling one from nothing. Cost: about 10 sessions.

## 7. Measures

| | Measure | Today |
|---|---|---|
| U-S | Saying: the share of the corpus's declarations and rules that MOSS says | One sheet: every declaration, not every selector. Corpus: not measured |
| U-D | Drawing: the application screens that pass boxes, pixels and text natively | Not measured. On web sites: 22 of 163 |
| U-K | Knowing: of what a target does not draw in the corpus, the share that is reported; and the traps and silent cases of section 3 still open | The share: not measured. Open: 4 traps and 7 silent cases |
| U-V | Seeing: the time from a saved file to a picture, and to an error | Not measured |
| U-C | Changing: of three changes asked for, how many are done, how many break something else, in how many builds | Not measured |
| D7 | The model's result: required elements and states present and working under the scripted actions; how often two judges who do not know which is which prefer one arm's screen to another's | Not measured |

## 8. Order and stops

1. U0: what the native host does with a plain sheet and with MOSS.
2. U1.2: an agent has MOSS and sees its screen, states included.
3. U1.1: the text, with the traps as they are.
4. U1.4: the baseline, the changes, the demand list.
5. U2.3 and U2.4, handed to the rewrite of MOSS; U2.2.
6. Q7 again on the rewritten MOSS (6 runs), then U1.3, U2.1, U3.1 and lane 4 by the demand list.

Stops: if the typed MOSS arm is as good as the plain CSS arm on the first version and better on the changes,
approach D is confirmed and lane 3's converter is dropped. If it is worse on both, approach D is put back to the
author with the figures. If the gap with HTML and CSS is only native, the work is lane 4's alone. If U0 shows the
two are drawn the same natively, the native column of U2.1 is one column.

## 9. Decisions for the author

| | Decision | If he does not decide |
|---|---|---|
| I-1 | The direction: D (MOSS around, CSS inside), A, B or C | Lanes 0 and 1 go on, since every direction needs them; U2.3 waits |
| I-2 | Where the changes to MOSS land. Said on 2026-12-17: LilyFrame's interface core is Rust, and MOSS is being rewritten as a Froglet syntax. To say still: whether this plan's requirements go into that rewrite now | U2.3 waits; the text for agents lists the traps as they are |
| I-3 | The native aim: every screen of the application corpus | Lane 4 keeps its present order |
| I-4 | Styles beside the markup: a `moss { … }` block in a `.fletx` file | An included file only |
| I-5 | A kit of components, and its visual language | No kit |
| I-6 | The probe U0, and Q7's 30 runs (24, then 6) | No baseline: the directions are argued, not measured |
| I-7 | MOSS under I1: CSS's names, `:focus`, `direction`, the slash, a breakpoint's form; the short names refused; the existing files rewritten once | The traps stay |
| I-8 | A CSS property the registry does not know: passed through and reported natively, or refused | Refused, as today |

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
- That the build links a plain sheet outside MOSS's layers, as the documents read.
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
- **Version 2**: this one.
