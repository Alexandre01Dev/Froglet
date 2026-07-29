-- Real-editor proof for completion, hover, go to definition and document symbols.
--
-- Headless Neovim with --clean: no plugin, no configuration, nothing of this repository on
-- the runtimepath. Neovim is driven as an ordinary LSP client and asked the same questions a
-- user's keystrokes would ask, at positions found in the buffer rather than hard-coded.
--
-- Usage:
--   nvim --headless -l nvim-features.lua <server-dll> <flet-file>

local server_dll = vim.v.argv[#vim.v.argv - 1]
local target = vim.v.argv[#vim.v.argv]

local function out(line)
  io.stdout:write(line .. "\n")
end

vim.cmd.edit(vim.fn.fnameescape(target))
local bufnr = vim.api.nvim_get_current_buf()
vim.bo[bufnr].filetype = "froglet"

local client_id = vim.lsp.start({
  name = "froglet-lsp",
  cmd = { "dotnet", server_dll, "--stdio" },
  root_dir = vim.fn.fnamemodify(target, ":h"),
}, { bufnr = bufnr })

local client = client_id and vim.lsp.get_client_by_id(client_id)
if not client then
  out("ECHEC: le client LSP n'a pas demarre")
  vim.cmd("cquit 1")
  return
end

-- Wait for the server to be ready to answer rather than for a fixed delay.
local ready = vim.wait(30000, function()
  local response = client:request_sync("textDocument/documentSymbol",
    { textDocument = vim.lsp.util.make_text_document_params(bufnr) }, 5000, bufnr)
  return response ~= nil and response.result ~= nil
end, 100)

if not ready then
  out("ECHEC: le serveur n'a pas repondu en 30 s")
  vim.cmd("cquit 1")
  return
end

out("serveur    : " .. client.server_info.name .. " " .. client.server_info.version)

-- What Neovim itself will allow the user to do. This asks `supports_method`, the same gate
-- Neovim uses before running `K` or `gd`, rather than poking `server_capabilities` directly:
-- the server announces hover and definition through dynamic registration, which never lands
-- in that table, so reading it would report "unsupported" for features that work.
out("capacites  :")
for _, method in ipairs({
  "textDocument/completion",
  "textDocument/hover",
  "textDocument/definition",
  "textDocument/documentSymbol",
}) do
  out(string.format("  %-30s %s", method,
    client:supports_method(method, bufnr) and "utilisable" or "REFUSÉ"))
end

--- Finds a 0-based line/character position just past `marker` in the buffer.
local function position_after(marker)
  local lines = vim.api.nvim_buf_get_lines(bufnr, 0, -1, false)
  for index, line in ipairs(lines) do
    local start = string.find(line, marker, 1, true)
    if start then
      -- string.find returns a byte index; the protocol wants UTF-16 characters, and letting
      -- Neovim do the conversion is the point — a hand-rolled one would prove nothing.
      local byte_col = start + #marker - 1
      return { line = index - 1, character = vim.str_utfindex(line, "utf-16", byte_col, false) }
    end
  end
  error("marker not found in buffer: " .. marker)
end

local function request(method, params)
  local response = client:request_sync(method, params, 10000, bufnr)
  if response == nil or response.err then
    out("ECHEC: " .. method .. " " .. vim.inspect(response and response.err))
    vim.cmd("cquit 1")
  end
  return response.result
end

local document = vim.lsp.util.make_text_document_params(bufnr)

-- Document symbols -----------------------------------------------------------------------
local symbols = request("textDocument/documentSymbol", { textDocument = document })
out("symboles   : " .. #symbols)
for _, symbol in ipairs(symbols) do
  local children = {}
  for _, child in ipairs(symbol.children or {}) do
    table.insert(children, child.name)
  end
  out(string.format("  %s%s", symbol.name,
    #children > 0 and ("  { " .. table.concat(children, ", ") .. " }") or ""))
end

-- Completion -----------------------------------------------------------------------------
local completion = request("textDocument/completion", {
  textDocument = document,
  position = position_after("var message = "),
})
local items = completion.items or completion
local labels = {}
for _, item in ipairs(items) do
  labels[item.label] = true
end
out("completion : " .. #items .. " propositions")
for _, expected in ipairs({ "fun", "print", "accueillir", "Grenouille", "héros" }) do
  out(string.format("  %-14s %s", expected, labels[expected] and "présent" or "ABSENT"))
end

-- Hover ----------------------------------------------------------------------------------
local hover = request("textDocument/hover", {
  textDocument = document,
  position = position_after("fun accueil"),
})
out("survol     : " .. (hover and hover.contents.value:gsub("\n", " | ") or "rien"))

-- Go to definition -----------------------------------------------------------------------
local definition = request("textDocument/definition", {
  textDocument = document,
  position = position_after("print(messag"),
})
local location = definition[1] or definition
if location and location.range then
  local line = vim.api.nvim_buf_get_lines(bufnr, location.range.start.line, location.range.start.line + 1, false)[1]
  out(string.format("definition : ligne %d — %s",
    location.range.start.line + 1, vim.trim(line)))
else
  out("definition : rien")
end

vim.cmd("qall!")
