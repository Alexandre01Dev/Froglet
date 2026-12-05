-- Configuration for Neovim 0.11's built-in `vim.lsp.config` / `vim.lsp.enable` mechanism,
-- which is also what current nvim-lspconfig consumes.
--
-- With this file on the runtimepath, a user needs only:
--
--     vim.lsp.enable("froglet_lsp")
--
-- and nothing else. The standalone `require("froglet").setup()` path remains for older
-- Neovim versions and for anyone who prefers explicit control; both end up talking to the
-- same server, resolved the same way.

local server = require("froglet.server")
local languages = require("froglet.languages")

local cmd = server.resolve(vim.fn.getcwd()) or { "froglet-lsp", "--stdio" }

return {
  cmd = cmd,
  cmd_cwd = server.working_directory(),
  -- From the language registry (Editors/Languages, generated into lua/froglet/registry.lua): froglet, fletx, moss.
  -- A language a workspace package brings is added when the server starts (on_init, lua/froglet/languages.lua).
  filetypes = languages.filetypes,
  on_init = function(client)
    languages.adopt(client)
  end,
  -- The plugin's own rule, shared with require("froglet").setup(): the nearest *.frogproj, else
  -- project.pad (or the legacy froglet.fletproj), else the file's folder — and a .fleti contract joins the server it was opened from.
  -- (A root marker cannot say "*.frogproj": markers are literal names.)
  root_dir = function(bufnr, on_dir)
    on_dir(server.root_for_buffer(bufnr))
  end,
  on_attach = function(client, bufnr)
    server.check_version(client)
    server.protect_contract(client, bufnr)
  end,
}
