-- Real-editor proof for semantic highlighting and the comfort features.
--
-- Headless Neovim with --clean. What makes this proof worth more than the JSON-RPC test is
-- that it reads back through `vim.lsp.semantic_tokens.get_at_pos` — Neovim's own decoding of
-- the delta-encoded token stream, driving its own highlighter. If the encoding were off by one
-- group, or a token's length were wrong, the roles below would land on the wrong words.
--
-- Usage:
--   nvim --headless -l nvim-semantic-tokens.lua <server-dll> <flet-file>
--
-- The file is expected to be the one in the handoff:
--   fun sauter(hauteur, force) {
--       var résultat = hauteur
--       résultat = résultat + force
--   }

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

out("capacites  :")
for _, method in ipairs({
  "textDocument/semanticTokens/full",
  "textDocument/references",
  "textDocument/rename",
  "textDocument/signatureHelp",
}) do
  out(string.format("  %-34s %s", method,
    client:supports_method(method, bufnr) and "utilisable" or "REFUSÉ"))
end

local tokens = client:request_sync("textDocument/semanticTokens/full",
  { textDocument = vim.lsp.util.make_text_document_params(bufnr) }, 10000, bufnr)
out(string.format("jetons     : %d (%d entiers)", #tokens.result.data / 5, #tokens.result.data))

-- Let Neovim decode and apply them, then ask it what it believes about each word.
vim.lsp.semantic_tokens.force_refresh(bufnr)
vim.wait(3000, function() return false end, 100)

out("roles vus par Neovim :")
for _, probe in ipairs({
  { 0, 4, "sauter" },
  { 0, 11, "hauteur" },
  { 1, 8, "résultat (déclaration)" },
  { 2, 4, "résultat (affectation)" },
}) do
  local highlights = vim.lsp.semantic_tokens.get_at_pos(bufnr, probe[1], probe[2])
  local first = highlights and highlights[1]
  out(string.format("  %-26s -> %s%s", probe[3],
    first and first.type or "aucun",
    first and first.modifiers and first.modifiers.declaration and " (declaration)" or ""))
end

vim.cmd("qall!")
