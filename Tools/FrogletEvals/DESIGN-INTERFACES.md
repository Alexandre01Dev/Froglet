# Interfaces an AI writes well: a plan for `.fletx`, MOSS and LilyFrame

Version 1, 2026-12-17. Status: draft for the author's approval; nothing of it is built. It is the interface part
of `DESIGN-AI-FIRST.md` (its step P1.9, its trial Q7, its measure D7) and follows its rules R1 to R8.

## 1. Aim

The author, on 2026-12-17: the interfaces an AI writes for him in `.fletx` with LilyFrame are too basic, well
below what the same AI writes in HTML and CSS, although the markup is HTML tags in the end. He asks for a plan
that makes MOSS and `.fletx` as capable as CSS, and for an analysis of the two languages: what in them works
against a model that has to learn them, whether it can be fixed, or whether the direction must change so that
the model's quality does not drop.

"As capable as CSS" is four things, and each can be measured:

1. **Saying.** Whatever a style sheet can say, an interface in `.fletx` can say.
2. **Drawing.** What is said is drawn the same in a browser and in LilyFrame's native host.
3. **Knowing.** A model knows what it may write and is told at once when it writes something else. Nothing is
   dropped without a word.
4. **Seeing.** A model sees the screen it made.

If "as performant as CSS" meant speed: the native host's speed and memory are measured in LilyFrame's own
documents (`docs/rust-ui-layout-speed.md` and others) and are not the subject here.

## 2. What is known

Read on 2026-12-17 in Froglet's `docs/froglet/fletx.md` and in LilyFrame's documents at `origin/main` (c6be8adb).
Nothing was built or run for this plan.

| | In a browser (`frog build --target web`) | In LilyFrame's native host (`frog build --lib`) |
|---|---|---|
| Saying, with a `.css` file beside the page | All of CSS: the page links the file as it is | The page and its sheets go to the host's own HTML and CSS compiler *(not verified by a run)* |
| Saying, in typed MOSS | About a hundred CSS properties (99 CSS names in `PropertyRegistry.cs`). A style is a named value with variants, states and themes: no selectors, no cascade. `grid` is a list of column tracks only | The core properties. The web-only ones, structural conditions, pseudo-elements and page rules are reported (LF1201, LF1207) and left out |
| Drawing | The browser | Measured by LilyFrame against Edge 158 on 175 real pages (`docs/fidelity.md`, 2026-11-24): boxes within 0.5 px, mean 63.6 %, median 75.6 %; of 163 static pages, 22 pass boxes, pixels and text together in the C# host and 15 in FrogLight. On web-platform-tests, 327 of 339 compiled flexbox pages |
| Knowing | A `style` element is refused (FLET1912); `style={…}` takes a map and its names are not checked; no fragment (FLET1910). Errors come only from a build: `frog check` and the editors do not take `.fletx` | The page compiler runs "best effort": what it does not draw is laid out some other way. Whether the page's author is told is not verified |
| Seeing | No command. A headless browser is on the agents machine | FrogLight's hot reload already writes a capture (`shot.bmp`); `LilyFrameDesktop --capture` exists |

Other facts:

- **Typed MOSS can carry a rich screen.** The project window of this repository is one: 1,177 lines of typed
  MOSS (`Tools/ProjectWindow/styles/project.moss`), with tokens, a dark theme and a window frame. The 17 `.moss`
  files of the repository hold 4,290 lines.
- **Typed MOSS against one hand-written sheet.** LilyFrame's `docs/moss-scalpel-gap.md` reads the style sheet of
  the Scalpel inspector (837 lines, 564 rules, 1,843 declarations). Since 2026-12-03 every one of its
  declarations compiles in typed MOSS. What typed MOSS still does not say: a selector that only scopes (133
  rules, and 57 that reach an element by its tag: each such element takes a style of its own), the direct-child
  relation (18 rules), lists of selectors (46 rules). The equivalence is checked in a browser, computed property
  by computed property.
- **Two style sources, kept apart.** LilyFrame has typed MOSS, and a "standard CSS web mode" that passes a sheet
  through untouched, for a browser. Its `docs/moss.md` says that standard CSS in the native FrogLight "is a
  requested future goal" and that a rule a target cannot render "must produce an explicit diagnostic". Its
  `docs/fidelity.md` measures the native host on 175 ordinary HTML and CSS pages. Read together: the native page
  compiler already takes ordinary CSS, and what is still to come is its link with components and with MOSS. To
  confirm with the author.
- **No kit of components.** Froglet's packages (`Bundled/`) hold `std.dom` and no ready buttons, dialogs or
  tables. A model writing HTML reaches for a kit it knows by heart.
- **Nothing to imitate, nothing measured.** None of the 402 usage examples holds a `.fletx` file, and no task of
  the evaluation suites asks for a screen.

Not known: which CSS a model reaches for when asked for a rich screen; how much of it the native host draws;
whether a model writes a poorer screen in typed MOSS than in CSS (section 3 says where it would, Q7 measures it).

## 3. The two languages against what a model already knows

A model has read a great deal of HTML, CSS and JSX, and nothing of `.fletx` or MOSS. Wherever one of the two
looks like what it knows and behaves otherwise, it writes its habit. Each difference below is of one kind:
**refused** (an error with a code: it costs a round, and a good message ends it), **gap** (refused, and nothing
says the same thing), **trap** (accepted, and means something else), **silent** (accepted, and nothing happens).
Traps and silent cases are the ones that lower quality, because nothing tells the model.

Counts are lines in the logs of the author's agents: for `.fletx`, among the 21,642 error lines of Froglet
(general plan, section 2.2); for MOSS, among 662 error lines of its own (codes `LF…`), found in 36 session
files. They count errors: a poor screen leaves none. Some of what was refused then is accepted since.

### 3.1 `.fletx`

| What a model writes by habit | What `.fletx` does | Kind | In the logs | The fix |
|---|---|---|---|---|
| `className=` | Refused (FLET1920, which also covers an attribute the element does not have) | Refused | 85 lines | `frog fix` rewrites it; the message names `class` |
| A `style` element in the markup; `script`, `link` | Refused (FLET1912) | Refused | 46 lines | The message says where styles go; or a `style` block is accepted (decision I-4) |
| `{cond && <X/>}`, a `Bool` or an untyped `var` in a hole | Refused (FLET1922) | Refused | 114 lines | The message names `{if (c) a}` and the typed `var` |
| `<>…</>` | Refused (FLET1910) | Gap | 2 lines | Accept a fragment: the document already lists it as a limit |
| `onClick={() => …}` | A listener says its whole type and takes the event; an assignment needs a block (FLET1933) | Refused | Not counted | The message shows the listener's form; examples |
| `useState` and a setter | `state count = 0;` then `count += 1;` | Own construct, simpler | Not counted | The text and the examples |
| `style="color: red"`, `style={{…}}` | `style={…}` takes a map; a name that does not exist draws nothing | Silent | Leaves no error | Check the names (P3.10 of the general plan) |
| A store's list changed in place | The page is not drawn again until `touchName()` is called | Silent | Leaves no error | A check that finds a store field changed in place with no `touch` after it |
| `include "app.moss"` with a `frog` built without LilyFrame | Refused (FLET1280): no style can be included at all | Environment | 101 lines | No `frog` without MOSS reaches an agent or a user |
| Asking the checker before building | `frog check` does not take `.fletx` | Slow answer | – | P3.10 |

Reading. `.fletx` is close to JSX: tags, holes, components as functions, `onClick`. Almost every difference is
refused with a code, and the codes are few in the logs: about 400 lines carry a markup code (FLET19xx), when
about 2,000 name a `.fletx` file. Most errors in a `.fletx` file are errors of Froglet itself, which the general
plan treats. Two differences are silent and one is the environment: those three are what to fix first. **The
direction of `.fletx` does not need to change.**

### 3.2 Typed MOSS

MOSS looks like CSS (braces, `property: value`, `:hover`, `@keyframes`) and is another language: a style is a
named value with typed variants, and there is no selector and no cascade.

| What a model writes by habit | What typed MOSS does | Kind | In the logs | The fix |
|---|---|---|---|---|
| `border-radius`, `flex-direction`, `justify-content`, `align-items`, `box-shadow` | Refused as unknown (LF1101): MOSS has its own short names, `radius`, `direction`, `justify`, `align`, `shadow`. The repository's 17 files use only those (`radius` 99 times, `border-radius` never) | Refused | 248 lines: `flex-direction` 78, `align-items` 47, `border-radius` 40, `box-shadow` 33, `flex-wrap` 31, `justify-content` 11, `flex-shrink` 8 | Accept every CSS name; a test generated from the registry proves it |
| `direction: rtl` | `direction` is `flex-direction` | Trap | Leaves no error | The CSS word keeps its CSS meaning (I1) |
| `:focus`, `:focus-visible` | `:focus` is CSS's `:focus-visible`, which is itself refused (LF1014); CSS's `:focus` is written `:focused` | Trap, and refused | 12 lines for `:focus-visible` | The same |
| `font: 600 13px/1.4 Inter` | No slash: `/` is a division | Trap, or refused | Not counted | Accept the slash inside `font` |
| "A hovered item reacts, selected or not" | A variant wins over the base's `:hover` whatever the condition: a selected item stops reacting unless the variant says its own `:hover` again | Silent | Leaves no error | A check: a variant that sets a property the base sets under a state, without that state |
| `.card .title { }`, `a > b`, `a, b { }` | No selector: refused | Another way of thinking | Not counted | Not a fix: the text presents a style as a recipe (a base, variants, combinations), a shape models know from component libraries; the converter of U3.2 |
| `@media (max-width: 768px)` | Named breakpoints: `@medium { }` | Refused | Not counted | The message names the form |
| `var(--space-md)`, `color-mix()`, a gradient | A token by its name, `space.md`; `var(x)` is a value set at run time; values hold no function but a few | Refused | 20 lines of an unknown function, 14 of them `color-mix()` | The message names the form; the registry grows |
| `grid-template-columns`, `grid-column`, `object-fit`, `background-size`, `font-feature-settings` | Not in the registry; `grid` is a list of column tracks | Gap | About 140 lines over some 25 names: grid 27, `object-fit` 15, `font-feature-settings` 15, `stroke-dashoffset` 12, `background-size` 10 | The registry grows (U3.3) |
| `:hover { :last-child { } }` | A fixed order of nesting | Refused | 3 lines | The message gives the order |

What is good for a model and must be kept: every diagnostic has a stable code, a place, an explanation and, where
it is mechanical, a fix; a style, a variant or a token that does not exist does not compile; precedence is stated
by the language and not computed from specificity.

Reading. MOSS is the harder of the two for a model, because it borrows the look of CSS without its meaning. The
logs say it plainly: 453 of its 662 error lines are an unknown property, and more than half of those (248) are
the standard CSS name of something MOSS spells its own way. What is wrong is of two sorts:

- **Fixable inside the language**, and best fixed before anything is public, while 17 files here and 39 in
  LilyFrame are all that exist: the three traps, the CSS names, the silent case, the messages. After that, MOSS
  is "CSS declarations inside typed recipes", and one page teaches it.
- **Not fixable, because it is the design**: no selectors. That is also what gives the checked names. A model
  asked for a rich screen from nothing thinks in selectors, and in typed MOSS it has to name every element.

So the language does not need to be replaced. **Its place does**: MOSS must stop being the door every style goes
through. A screen written from nothing is styled in plain CSS, which the model knows; MOSS holds the design
system (tokens, themes, the styles of shared components), written once and then used by name, where its types
help the model instead of slowing it. That is rule I3 and approach C below. Whether typed MOSS really lowers what
a model produces is not measured: Q7 has an arm for it.

## 4. Rules, beside R1 to R8

| | Rule | Guards against |
|---|---|---|
| I1 | The web is the standard. A tag, a property, a selector or a value that exists on the web means what it means there, or is refused | A second meaning of CSS |
| I2 | Nothing is dropped without a word. What a target cannot draw is reported with the file, the line and the nearest form it does draw | A poor screen and no error |
| I3 | CSS is enough. A screen can be styled with plain CSS alone on both targets. Typed MOSS adds types (tokens, variants, themes) and is never a toll | A model pushed through a language it has never seen |
| I4 | A table of what is accepted is generated from the registries and the tests, never written by hand | A table that lies after a month |
| I5 | Each of the four things has its number (section 7). Work is ordered by those numbers and by the CSS models really write | Chasing all of CSS |

## 5. Approaches

- **A. Typed MOSS alone, grown until it says all of CSS.** One typed language. But every model must learn it,
  MOSS runs after CSS for ever, and section 3.2 shows the two think differently.
- **B. CSS alone, MOSS retired.** Models know it. But `.fletx` loses what MOSS gives an agent in a real project:
  a style name, a variant or a token that does not exist does not compile.
- **C. CSS first, MOSS as its typed layer, and a tool between the two.** Recommended. A model writes the CSS it
  knows; the build draws it on both targets or says what it cannot; a converter turns a sheet into typed MOSS
  when the author wants the types; MOSS's names and meanings are CSS's wherever CSS has one. It is rule I3, and
  decision I-1.

## 6. The work

Each step names its repository. LilyFrame's work is done there, under its own rules (decision I-2).

**Lane 1: now, in Froglet's repository, with no change to a compiler.**

- **U1.1 The text for agents** (part of P1.3 and of the pack). Styles go in a `.css` file beside the page, or in
  MOSS; `class="…"` takes ordinary class names; each habit of section 3 with what to write instead; typed MOSS
  in one page, as recipes. Cost: 1 session.
- **U1.2 A picture of the screen, and a `frog` that has MOSS.** A script that builds the page for the web and
  captures it with the headless browser; then the same through the native host's own capture. Before it, the
  `frog` of the agents machine is built with LilyFrame's MOSS compiler. Cost: 1.5 sessions.
- **U1.3 Ten rich screens with their sheets**, as examples and as starting points: a settings page, a table
  with filters, a dashboard, a form with validation, a chat, a file tree with a detail pane, a dialog flow, a
  pricing page, a log viewer, an editor frame. Cut from real applications first (the project window,
  `Froglet.Registry/Web/Ui`, the author's own). Each builds, is captured, and is accepted by the author's eye: R6
  for a screen. None of them is one of Q7's six. Cost: 4 sessions.
- **U1.4 The baseline: Q7's first four arms**, with the author's yes (24 runs). The same six screens written in
  HTML and CSS; in `.fletx` as things are; in `.fletx` told to style in plain CSS; in `.fletx` told to style in
  typed MOSS, with its page. The last two say whether typed MOSS lowers what the model produces. The HTML and CSS
  answers also give the **demand list**: the CSS properties, selectors and rules a model reaches for, counted. It
  orders lanes 3 and 4.

**Lane 2: knowing.**

- **U2.1 The table of what is accepted** (LilyFrame, then Froglet's pack). One row per CSS property, selector
  form and rule; one column for typed MOSS, from its registry; one for the native host, from its page compiler's
  own lists and tests. Stop: if the native compiler has nothing to generate from, the first job is to give it a
  list, not to write the table by hand (I4). Cost: 3 sessions.
- **U2.2 The native host says what it does not draw** (LilyFrame). Its page compiler has a best-effort switch.
  For an application's own pages it is off, and each thing not drawn becomes a diagnostic with a code, the file,
  the line and the nearest accepted form (I2). What exists of this is to be read first. Cost: 3 sessions.
- **U2.3 MOSS under rule I1** (LilyFrame; changes to the language, decision I-7). Every CSS property name is
  accepted: that alone answers 248 of the 662 error lines. `:focus` and `direction` take their CSS meaning,
  with `:focus-visible` and `flex-direction` beside them; the slash is accepted in `font`. The files that exist are rewritten once by a tool, each rewriting
  checked by the browser comparison that exists. Cost: 4 sessions.
- **U2.4 The silent cases become checks**: a variant that hides the base's state (LilyFrame); a store field
  changed in place with no `touch` (Froglet, after checkpoint 2 of the general plan). Each must be certain, or it
  is not added. Cost: 2 sessions.
- **U2.5 The messages name the form to write**, for each refused habit of section 3: a selector, `@media`,
  `var(--x)`, a nesting order (LilyFrame); FLET1912, FLET1922, a listener's form (Froglet, after checkpoint 2).
- **U2.6 `frog check` takes a `.fletx` file** and checks the names in `style={…}` (P3.10 of the general plan);
  the language server then knows `.fletx`.

**Lane 3: saying, in typed MOSS.**

- **U3.1 Measure on a corpus**, not on one sheet: the ten rich screens, Q7's HTML and CSS answers, the Scalpel
  sheet, the author's applications. The share of declarations and of rules that typed MOSS says, by the gap
  report's own script made general. Cost: 2 sessions.
- **U3.2 A converter from CSS to typed MOSS** (LilyFrame). It does by tool what the gap report did by hand: a
  rule becomes a style, a variant, a `when in`, a page rule; what has no typed form stays in a plain sheet
  beside, and is listed. Each conversion is checked by the browser comparison that exists. It also gives pairs
  of CSS and MOSS for the pack, each verified equal (R6). Stop: under 80 % of the corpus's rules converted, the
  converter is dropped and screens written by a model stay in plain CSS. Cost: 6 sessions.
- **U3.3 The registry grows by demand.** The properties and values the corpus uses most and typed MOSS refuses,
  heaviest first. The logs give a first list: grid (columns, rows, placement), `object-fit`,
  `font-feature-settings`, `background-size`, `stroke-dashoffset`, `color-mix()`. Each addition follows I1.
- **U3.4 A `style` block inside a `.fletx` file**, scoped to the component: a change to the language (R1). Its
  evidence: the 46 lines of FLET1912 in the logs, and how often a model writes one in Q7. Decision I-4.

**Lane 4: drawing, in the native host.** LilyFrame's road, with its own benches; this plan does not plan it
again. It adds three things:

- a corpus of **application screens** in the fidelity bench (the ten rich screens, Q7's answers, the author's
  applications): the 175 pages measured today are web sites;
- the **order**: what the demand list shows models use and the host does not draw comes first;
- the **aim** (decision I-3): every screen of the application corpus passes boxes, pixels and text natively.

**Lane 5: a kit of components** (decision I-5). A small kit in `.fletx` and MOSS (button, field, select, dialog,
tabs, table, list, menu, toast, card), in the author's visual language, each with its picture in the pack. A
model then composes a rich screen instead of styling one from nothing, and MOSS is where it belongs: written
once, used by name. Cost: about 10 sessions. Judged by Q7 with one more arm.

## 7. Measures

| | Measure | Today |
|---|---|---|
| U-S | Saying: the share of the corpus's declarations and rules that typed MOSS says | One sheet: every declaration, not every selector. Corpus: not measured |
| U-D | Drawing: the application screens that pass boxes, pixels and text natively | Not measured. On web sites: 22 of 163 |
| U-K | Knowing: of what a target does not draw in the corpus, the share that is reported; and the traps and silent cases of section 3 still open | The share: not measured. Open: 3 traps and 3 silent cases |
| U-V | Seeing: the time from a saved file to a picture, and to an error | Not measured |
| D7 | The model's result: required elements and states present; how often two judges who do not know which is which prefer the `.fletx` screen to its HTML twin; the same between the plain CSS arm and the typed MOSS arm | Not measured |

## 8. Order and stops

1. U1.1 and U1.2: an agent is told where CSS goes, has MOSS, and sees its screen. 2.5 sessions.
2. U1.4, then U1.3: the baseline and the demand list; the examples.
3. U2.3 and U2.4, if decision I-7 is yes: the traps and the silent cases, while few files exist.
4. U2.1 and U2.2: the table, and a host that says what it does not draw.
5. Q7's last arm (6 runs): the same screens with all of the above.
6. U3.1; then U3.2, U3.3 and lane 4 by the demand list.

Stops: if the last arm shows no gap left with HTML and CSS in a browser, lanes 3 and 5 are no longer needed for
the model's sake and are judged on their own merits. If the gap is only native, the work is lane 4's alone. If
the typed MOSS arm is as good as the plain CSS arm, rule I3 stays but nothing pushes a model away from MOSS. If
the demand list holds little that typed MOSS refuses, U3.3 ends there.

## 9. Decisions for the author

| | Decision | If he does not decide |
|---|---|---|
| I-1 | The direction: C (CSS first, MOSS as its typed layer), A or B | Lanes 1 and 2 go on, since all three need them; lane 3 waits |
| I-2 | Who changes LilyFrame, and in which language. Its style library is C#, its native host Rust. This plan takes the freeze on C# to be the Froglet compiler's, not LilyFrame's | Everything marked LilyFrame waits |
| I-3 | The native aim: every screen of the application corpus | Lane 4 keeps its present order |
| I-4 | A `style` block in a `.fletx` file | No; asked again with Q7's counts |
| I-5 | A kit of components, and its visual language | No kit |
| I-6 | Q7's 30 runs (24, then 6) | No baseline: lanes 3 to 5 have no order and wait |
| I-7 | MOSS under I1: the CSS names accepted, `:focus`, `direction` and the slash in `font` given their CSS meaning, the existing files rewritten once | The traps stay, and the text for agents lists them |

## 10. Limits

- A browser's CSS is the work of large teams over decades. The aim is the screens of applications, not the web.
- Typed MOSS will always be behind CSS, which grows each year. That is why CSS alone must be enough (I3).
- Taste is not measured; two blind judges only compare.
- The kits models know by heart are the web's. Their generated CSS is plain CSS: it passes in a browser, and
  natively it is worth what lane 4 has reached.
- Section 3 comes from reading two documents and the repository's files. It finds where a model would stumble;
  only Q7 says how much that costs.

## 11. Not verified

- That a `.css` file beside a `.fletx` page reaches the native host, and how much of it is drawn.
- What the page compiler reports when best effort is off.
- That the `frog` of the agents machine can be built with LilyFrame's MOSS compiler.
- What typed MOSS answers today to each name the logs show refused (`text-decoration` and `list-style` were
  added since); what it answers to a slash in `font`.
- The count of 99 CSS names (a search of the registry's source, not its public list).
- The reading of LilyFrame's two statements about CSS in section 2.
- The codes FLET1960 to FLET1992, which appear in the logs and in no document read here.
- Every cost: all are guesses in agent sessions.
