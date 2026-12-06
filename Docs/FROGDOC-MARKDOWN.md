# Frogdoc Markdown

The Markdown of a package's README and of its docs pages (`docs/*.md`, Docs/FROGPKG.md « Docs »), as frogpkg shows
them: CommonMark with GitHub's tables, task lists, autolinks and strikethrough, and a few additions a package page
needs: its own images, admonitions, tabs, badges and titled code blocks. There is nothing to declare: frogpkg reads
every README and docs page this way, and everything below is also plain Markdown that other readers show as text
(an admonition as a quote, a tab as a `:::` line, a badge as an image that does not load).

Nothing a publisher writes runs or loads anything from elsewhere. The Markdown becomes a tree of a closed list of
kinds (`SafeMarkdown.Model`, `Froglet.Registry/Security/SafeMarkdownModel.cs`) that the page's components draw, every
string as text: there is no kind for HTML, a script, a style or a frame, so none can reach the page, whatever the
Markdown says.

## What stays as CommonMark says

- Headings get an anchor (`#` and GitHub's rules for the id), paragraphs, emphasis, `~~deleted~~`, `^sup^`, `~sub~`,
  `++inserted++`, `==marked==`, lists, task lists, quotes, rules, tables with their alignment, inline code.
- Links: `http(s)` and `mailto:` addresses, and relative ones (another page of the package's docs, an anchor). Any
  other scheme (`javascript:`, `data:`, `file:`…) or a protocol-relative address (`//host`) becomes `#`. Links to
  other sites carry `rel="nofollow noopener noreferrer ugc"`.
- Raw HTML is never HTML: `<b>x</b>` is shown as the text `<b>x</b>`.
- Code blocks are coloured on the server by their language (Docs/FROGPKG.md « The site ») and have a copy button.
- Limits: 512 KB of Markdown, 50,000 nodes, nesting 32 deep; past them the rest is left out or shown as `…`.

## Images the package ships

```markdown
![The tidy command at work](docs/images/tidy.png)
```

An image is shown only when it is a file of the same version's archive, named by a relative path, of one of these
kinds: PNG, JPEG, GIF, WebP. SVG never (it can hold scripts). At most 32 images a document; past them, an image is a
link.

- In the README, the path is from the archive's root, the file at most 1 MiB. The registry serves it from
  `/packages/{name}/{version}/assets/{path}`, and only if its first bytes are those of its kind (not only its name):
  the archive's bytes, `Content-Type` of that kind, `X-Content-Type-Options: nosniff`,
  `Content-Security-Policy: default-src 'none'; sandbox`, cached for good (a version never changes).
- In a docs page, the path is from the page's folder, the image one of `docs/` (at most 2 MiB, Docs/FROGPKG.md
  « Documentation packages »), served with the rest of the version's docs under `/docs/{name}/{version}/`.

Any other image — an address on another site, a path the archive does not hold, another kind — is shown as a link to
it, labelled with its alt text (« image » when it has none): nobody's browser fetches a third party's file by opening
a package page, so nobody is tracked by one.

## Admonitions

GitHub's alerts: a quote whose first line is one of five markers.

```markdown
> [!NOTE]
> frog caches the archive; `frog tool update` fetches a new one.

> [!WARNING]
> The `fs` sandbox key lets the command write in the folder it runs in.
```

`NOTE`, `TIP`, `IMPORTANT`, `WARNING`, `CAUTION`, each with its title and colour (blue, green, violet, amber, red),
the rest of the quote as its content. Any other `[!KIND]` is an ordinary quote that starts with it.

## Tabs

A container of tabs, each tab a container with its label: the same thing said several ways (one per platform, one
per language).

```markdown
:::: tabs
::: tab Windows
    frog tool install alice.tidy
:::
::: tab macOS and Linux
    frog tool install alice.tidy && tidy --help
:::
::::
```

The outer fence is longer than the inner ones (four colons, then three), as CommonMark's containers nest. A label is
plain text, at most 40 characters; a group holds at most 8 tabs; a tab outside a group, or anything else inside a
group, is shown as it would be without the container. Without script, the tabs are shown one under the other, each
under its label, and the group's tab list (`role="tablist"`, written by the page like the rest) stays hidden;
`app.js` shows it, one panel at a time (the first open; the arrows, Home and End move between tabs) and hides the
labels. No other container (`::: note`, `::: details`…) has a meaning yet: its
content is shown, the fence lines are not.

## Badges

A badge is an image whose address is `badge:`, drawn by the page itself from its text: no image is fetched.

```markdown
![licence: MIT](badge:) ![tested: Windows, macOS, Linux](badge:ok) ![status: experimental](badge:warn)
![](badge:version) ![](badge:license) ![](badge:downloads)
```

- With text, the alt text is `label: message` (or a message alone), at most 60 characters, and what follows
  `badge:` is its tone: nothing, `ok`, `warn`, `bad` or `info`. An unknown tone is the plain one.
- With no text, `badge:version`, `badge:license` and `badge:downloads` show the version's own facts as the registry
  knows them (the version shown, its licence, the package's downloads), always true, never what the publisher
  claims. Any other name shows nothing.

The badges of other services (`https://img.shields.io/…`) are images of another site: shown as links, as above.

## Titled code blocks

```markdown
```froglet title="src/main.flet"
export fun main() { print("hi"); }
```
```

`title="…"` after the language (or `title=word`) puts a caption above the block, as text, at most 120 characters. The
other words of the info string keep their meaning (`run`, `values-off` for runnable examples, Docs/FROGPKG.md).

## Not in it

- Diagrams. A diagram language (Mermaid, Graphviz) needs a renderer, on the server for this site; until there is one,
  a `mermaid` or `dot` block is shown as code.
- Footnotes, definition lists, math, emoji shortcodes: written as text.
- Anything that loads or runs: HTML, scripts, styles, iframes, external images and fonts, `data:` addresses.
