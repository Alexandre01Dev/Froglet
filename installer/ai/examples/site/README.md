# A web page with one screen and its style

`ui/app.fletx` is the screen: markup in Froglet, one state. `ui/app.moss` is its style. There is no HTML file
and no CSS file: the build writes them.

Run: frog build --target web ui -o out

Then open `out/app.html` in a browser. It also holds `app.css` and `app.js`.
Change `ui/app.fletx` first. Build the folder `ui`, not the file: `frog build --target web ui/app.fletx` writes
`app.js` alone and drops the style without a word.
`frog new <name> --ui` makes a project with the same two files.
