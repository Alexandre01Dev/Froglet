// The settings of the site, settings.json:
//
//   address    where the site is served: the canonical addresses, the site map, llms.txt and the error page start from it
//   version    what the top bar says of the Froglet that the pages describe
//   languages  the folders of the site, in the order of the menu; the first is the one the pages are written in
//   icon       the picture of a browser's tab (SVG), from Site/
//   preview    the picture that goes with a link sent to somebody (PNG, 1200 x 630), from Site/
//   release    how Froglet is installed. Empty until the day of the release: pages then say that it cannot be installed
//              yet. On that day, fill all of it: address (the page of the releases on GitHub), date (2027-01-31) and
//              commands (one line for each system). Every <Install/> and llms.txt change with it, and the build names the
//              pages that still say by hand that nothing can be installed (phrases.mjs)
//   phrases    "list" or "refuse": what a build does of a page that holds a phrase of data/jamais.json
import fs from "node:fs";
import path from "node:path";

export function readSettings(site) {
    const settings = JSON.parse(fs.readFileSync(path.join(site, "tools", "settings.json"), "utf8"));
    const stop = (why) => { throw new Error(`Site/tools/settings.json: ${why}`); };
    const address = URL.canParse(settings.address) ? new URL(settings.address) : stop("address is the one the site is served at, https://…");
    if (address.search || address.hash) stop("address ends with the folder of the site, without ? or #");
    settings.address = address.href.replace(/\/$/, "");
    /** Where the site is on its host: "/", or "/folder/". */
    settings.root = address.pathname.replace(/\/?$/, "/");
    if (!(settings.languages?.length > 0)) stop("languages names at least one language");
    if (!["list", "refuse"].includes(settings.phrases)) stop('phrases is "list" or "refuse"');

    const { release } = settings;
    const commands = release.commands.filter((command) => command.text.trim());
    const filled = [release.address, release.date, commands.length > 0].filter(Boolean).length;
    if (filled % 3 !== 0) stop("release: the address, the date and the commands are filled the same day, all or none");
    if (filled && !(/^https:\/\//.test(release.address) && /^\d{4}-\d\d-\d\d$/.test(release.date))) stop("release: an address that starts with https://, a date such as 2027-01-31");
    /** null until the day of the release. */
    settings.release = filled ? { address: release.address, date: release.date, commands } : null;
    return settings;
}
