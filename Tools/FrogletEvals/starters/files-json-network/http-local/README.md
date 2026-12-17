# files-json-network/http-local

A JSON API (`server.flet`, `include http`) and a client (`client.flet`) calling it on 127.0.0.1:18085 with curl,
since std has no HTTP client. `project.pad` grants the port (`capability net`) and running curl (`process`).

Run: frog run server.flet > /dev/null & frog run client.flet; wait

The client's `DELETE /votes` stops the server, so the command ends. Needs `curl` on the PATH; works offline.
Change first: the routes of `server.flet` and the calls of `client.flet`; the port in all three files.
