-- Froglet support for Neovim: a thin client over the shared language server.
--
-- Everything this plugin knows about the language it learned from the server. There is no
-- index, no type table and no diagnostic logic here — that is the whole point of the exercise.

local server = require("froglet.server")
local languages = require("froglet.languages")

local M = {}

--- @class froglet.Config
--- @field cmd string[]|nil Override the server command entirely.
--- @field root_dir fun(path: string): string|nil Override project root detection.
--- @field settings table|nil Settings sent to the server.
--- @field on_attach fun(client: vim.lsp.Client, bufnr: integer)|nil
--- @field capabilities table|nil Client capabilities, e.g. from nvim-cmp.
--- @field auto_start boolean|nil Attach automatically to Froglet buffers (default true).
M.config = {
  auto_start = true,
}

local group = vim.api.nvim_create_augroup("Froglet", { clear = true })
local warned_about_missing_server = false

--- Starts (or reuses) a server for a buffer.
--- @param bufnr integer
function M.attach(bufnr)
  local path = vim.api.nvim_buf_get_name(bufnr)
  if path == "" then
    -- An unnamed buffer has no project and no path to resolve the server from.
    return
  end

  local cmd, origin, refused = M.config.cmd, "config.cmd", nil
  if not cmd then
    cmd, origin, refused = server.resolve(path)
  end

  if not cmd then
    if not warned_about_missing_server then
      warned_about_missing_server = true
      local message = "froglet-lsp was not found. Set vim.g.froglet_lsp_path, the FROGLET_LSP "
        .. "environment variable, or put the native frog on the PATH. See Editors/Neovim/README.md."
      if refused then
        message = ("A language server built inside this folder (%s) was not started: a folder you "
          .. "cloned could plant one. If you trust it, set vim.g.froglet_lsp_allow_repository_build = "
          .. "true in your own config. "):format(refused) .. message
      end
      vim.notify(message, vim.log.levels.WARN)
    end
    return
  end

  local root = M.config.root_dir and M.config.root_dir(path) or server.root_for_buffer(bufnr)

  vim.lsp.start({
    name = "froglet-lsp",
    cmd = cmd,
    cmd_cwd = server.working_directory(),
    root_dir = root,
    settings = M.config.settings or {},
    capabilities = M.config.capabilities,
    -- The languages a workspace package brings (lua/froglet/languages.lua).
    on_init = function(client)
      languages.adopt(client)
    end,
    on_attach = function(client, buffer)
      server.check_version(client)
      server.protect_contract(client, buffer)
      if M.config.on_attach then
        M.config.on_attach(client, buffer)
      end
    end,
  }, { bufnr = bufnr })

  vim.b[bufnr].froglet_lsp_origin = origin
end

--- Configures the plugin. Calling it is optional: the defaults work.
--- @param options froglet.Config|nil
function M.setup(options)
  M.config = vim.tbl_extend("force", M.config, options or {})

  -- :FrogletRun and, with nvim-dap, the `froglet` adapter and a configuration per backend (lua/froglet/run.lua).
  local run = require("froglet.run")
  run.create_commands()
  run.setup_dap()

  if M.config.auto_start == false then
    return
  end

  -- The filetypes froglet-lsp serves, from the language registry (lua/froglet/registry.lua).
  vim.api.nvim_create_autocmd("FileType", {
    group = group,
    pattern = languages.filetypes,
    callback = function(event)
      M.attach(event.buf)
    end,
  })

  -- Buffers already open when setup runs — reloading the config should not require
  -- reopening every file.
  for _, bufnr in ipairs(vim.api.nvim_list_bufs()) do
    if vim.api.nvim_buf_is_loaded(bufnr) and vim.tbl_contains(languages.filetypes, vim.bo[bufnr].filetype) then
      M.attach(bufnr)
    end
  end
end

--- Reports where the server came from, for `:checkhealth`-style troubleshooting.
function M.status()
  local path = vim.api.nvim_buf_get_name(0)
  local cmd, origin = server.resolve(path ~= "" and path or vim.fn.getcwd())

  if not cmd then
    return "froglet-lsp: not found"
  end

  return ("froglet-lsp: %s (from %s)\nroot: %s")
    :format(table.concat(cmd, " "), origin, server.find_root(path ~= "" and path or vim.fn.getcwd()))
end

return M
