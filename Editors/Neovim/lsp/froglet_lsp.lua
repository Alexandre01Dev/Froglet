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

local cmd = server.resolve(vim.fn.getcwd()) or { "froglet-lsp", "--stdio" }

return {
  cmd = cmd,
  filetypes = { "froglet" },
  root_markers = { "*.frogproj", "froglet.fletproj", ".git" },
  on_attach = function(client)
    server.check_version(client)
  end,
}
