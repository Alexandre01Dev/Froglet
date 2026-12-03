// Sets the theme the reader chose before the page paints (no inline script: the CSP forbids it).
(function () {
  try {
    var theme = localStorage.getItem("frogpkg-theme");
    if (theme === "light" || theme === "dark") document.documentElement.setAttribute("data-theme", theme);
  } catch (e) { /* storage refused: the system theme stays */ }
})();
