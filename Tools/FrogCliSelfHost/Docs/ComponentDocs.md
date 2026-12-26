# Document a component library for frogpkg

Put a public screen under the package's short name, just like a Froglet module.
For example, `ada.widgets` can ship `widgets.flet` and `widgets/views.fletx`.
With `sources = "src"`, both paths start under `src/`. If `project.pad` lists
API modules, include both `widgets` and `widgets.views` to publish both pages.

```fletx
include std.dom;

/// Shows the number of unread messages beside the folder name.
export fun Badge(text: String, count: Int = 1): Node {
    return <span>{text} ({count})</span>;
}
```

In the documentation package, `components/Badge.md` shows the declaration,
the required `text`, the default for `count`, the relative source location and
an example. In an application that depends on `ada.widgets`, use it like this:

```fletx
include std.dom;
import ada.widgets.views.{Badge};

export fun Inbox(): Node {
    return <Badge text="Inbox" count={3} />;
}
```

For regular `.flet` modules, put a `///` paragraph at the beginning of the file
and leave a blank line after it. Put `///` comments directly above exports and
members. `library/ada.widgets.md` shows the module description, a selective
import, the exported declarations, their parameters and return types, and
members grouped under the type they belong to. Overloads have separate entries.
Calls use parameter names as placeholders. The full machine-readable model
stays in `api.json`.

## What goes into generated pages

- The generator uses the link-free package file list. It reads the manifest
  with evaluation disabled. It parses screen files without loading their
  imports, styles or data. Library pages use the existing API model.
- Screen components are top-level `export fun` declarations with an uppercase
  initial and a `Node` or `Element` result. Internal and local functions,
  test files, form variants and nested projects have no pages. A screen with
  parse errors is skipped. Keep private notes in ordinary `//` comments;
  `///` comments and public defaults are publication material.
- Examples come from the public signature. Required strings, integers and
  booleans get sample values. Other required arguments use names from the
  signature; supply these in the calling screen. Examples are illustrative
  and are never compiled or executed by the generator.
- Generated filenames get a numeric suffix on collisions, including with an
  author's page. Comments are rendered as text; use hand-written pages for
  links, images and runnable examples.
- Up to 256 screen files are considered, at most 256 KiB per parsed screen
  and 4 MiB in total. Each category gets at most 100 pages and 1 MiB of
  Markdown. A page is limited to 128 KiB. Large modules stop between symbols
  and direct readers to `api.json`. The generator reserves room for the index
  and counts existing Markdown pages against frogdoc's 500-page limit.
