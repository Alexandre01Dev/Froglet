// The Froglet compiler in a Worker (froglet-page.js makes it). It is a Froglet program, src/main.flet, built for the web and
// translated to JavaScript (compiler.js): it takes the files of a program and answers with the module the page runs, or
// with what is wrong.
//   in:  { id, files: { name: text }, entry }     out: { id, answer }, or { id, stopped } when the compiler itself failed
//        { asked, files, what, file, offset }          { asked, answer }: what an editor asks about a place (pageAsk)
import { call } from "./compiler.js";

let given = []; // the files of the last program

self.onmessage = ({ data: { id, files, entry, asked, what, file, offset } }) => {
  try {
    const paths = Object.keys(files).map((name) => "/" + name);
    for (const path of given) if (!paths.includes(path)) call("pageRemoveFile", path);
    for (const name in files) call("pageAddFile", "/" + name, files[name].replace(/\r\n?/g, "\n"));
    given = paths;
    if (asked) self.postMessage({ asked, answer: call("pageAsk", what, "/" + file, offset) });
    else self.postMessage({ id, answer: call("pageCompile", "/" + entry) });
  } catch (error) {
    call("pageKeepBodies", true); // whatever it was in the middle of is forgotten
    self.postMessage({ id, asked, stopped: String(error?.message ?? error?.v?.m ?? error) });
  }
};
self.postMessage({ ready: true });
