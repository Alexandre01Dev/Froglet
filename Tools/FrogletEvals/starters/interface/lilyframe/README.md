# A LilyFrame site

One screen in Froglet markup (`ui/app.fletx`) and its typed MOSS style (`ui/app.moss`). There is no HTML file and no CSS file to write: the build writes them. `project.pad` says `site = "ui"`, so a bare `frog build` builds `ui/` into `build/web/`, and `frog check` checks every screen of `ui/`.

Run: frog build --target web ui -o build/web > /dev/null && ls build/web/app.html build/web/app.css

Then open `build/web/app.html` in a browser.
Change `ui/app.fletx` first, then its look in `ui/app.moss`. To add a page, write `ui/<name>.fletx` with `export fun App(): Node`.
