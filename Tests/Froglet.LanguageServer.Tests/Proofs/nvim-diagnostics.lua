-- Real-editor proof for the Froglet language server.
--
-- Runs headless Neovim as an ordinary LSP client — no plugin, no configuration file, nothing
-- from this repository on the runtime path — opens a deliberately broken .flet file, and
-- prints the diagnostics Neovim itself ended up holding. What it shows is therefore what a
-- user would see in the gutter, not what the server claims to have sent.
--
-- Usage:
--   nvim --headless -l nvim-diagnostics.lua <server-dll> <flet-file>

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

if not client_id then
  out("FAILED: the LSP client did not start")
  vim.cmd("cquit 1")
  return
end

local client = vim.lsp.get_client_by_id(client_id)
local uri = vim.uri_from_bufnr(bufnr)

-- Wait for the server to have finished an analysis rather than for a fixed delay, and rather
-- than for a non-empty diagnostic list — a file with no errors is a legitimate outcome that a
-- "wait until something appears" loop would report as failure.
local analysed = vim.wait(30000, function()
  if not client then
    return false
  end

  local response = client:request_sync("froglet/introspect/analysis", { uri = uri }, 5000, bufnr)
  return response ~= nil and response.result ~= nil and response.result.runs > 0
end, 100)

out("server     : " .. (client and client.server_info and client.server_info.name or "?")
  .. " " .. (client and client.server_info and client.server_info.version or "?"))
out("file       : " .. target)
out("attached   : " .. tostring(client ~= nil))

if not analysed then
  out("FAILED: the server did not analyse the file within 30 s")
  vim.cmd("cquit 1")
  return
end

local timing = client:request_sync("froglet/introspect/analysis", { uri = uri }, 5000, bufnr)
out(string.format(
  "analysis   : %d run(s), last %.1f ms, max %.1f ms",
  timing.result.runs, timing.result.lastMilliseconds, timing.result.maxMilliseconds))

-- Diagnostics are pushed, so they can land just after the analysis is recorded.
vim.wait(2000, function() return false end, 100)

local diagnostics = vim.diagnostic.get(bufnr)
out("diagnostics: " .. #diagnostics)

for _, diagnostic in ipairs(diagnostics) do
  -- Neovim counts columns in bytes; the server sent UTF-16 characters. Printing the text the
  -- range actually covers is what proves the two agree, on a line full of accents and emoji
  -- where they would otherwise disagree by several columns.
  local line = vim.api.nvim_buf_get_lines(bufnr, diagnostic.lnum, diagnostic.lnum + 1, false)[1] or ""
  local covered = string.sub(line, diagnostic.col + 1, diagnostic.end_col)

  out(string.format(
    "  line %d column %d (bytes)  [%s] %s",
    diagnostic.lnum + 1,
    diagnostic.col + 1,
    tostring(diagnostic.code),
    diagnostic.message))
  out(string.format("      underlined : %q", covered))
end

vim.cmd("qall!")
