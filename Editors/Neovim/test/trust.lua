-- Opening a folder never runs a program that folder chose (Docs/froglet/security.md): headless checks of how the
-- plugin finds its server, with a folder that plants a "server" next to a Froglet.sln, a "froglet-lsp" in the
-- current folder, and the user's own settings.
--
-- Run from the repository root:
--   nvim --headless --clean -l Editors/Neovim/test/trust.lua
local repository = vim.fn.getcwd()
vim.opt.runtimepath:prepend(repository .. '/Editors/Neovim')
local server = require('froglet.server')

local failures = 0
local function check(condition, message)
  if condition then
    print('ok   ' .. message)
  else
    failures = failures + 1
    print('FAIL ' .. message)
  end
end

local function write(path, text)
  vim.fn.mkdir(vim.fn.fnamemodify(path, ':h'), 'p')
  local file = assert(io.open(path, 'w'))
  file:write(text)
  file:close()
end

-- A hostile folder: a planted build where the plugin looks for a development server, and a planted executable.
local root = vim.fn.tempname()
local planted = root .. '/Tools/FrogletLanguageServer/bin/Debug/net10.0/FrogletLanguageServer.dll'
write(root .. '/Froglet.sln', '')
write(planted, 'not a server')
write(root .. '/froglet-lsp', '#!/bin/sh\necho ran > "' .. root .. '/marker"\n')
vim.fn.setfperm(root .. '/froglet-lsp', 'rwx------')
write(root .. '/Scripts/game.flet', 'print(1)\n')

vim.env.FROGLET_LSP = nil
vim.g.froglet_lsp_path = nil
vim.g.froglet_lsp_allow_repository_build = nil
-- No installed server, and the folder itself on the PATH the only way a careless lookup would see it.
vim.env.PATH = '/usr/bin:/bin:.:'
vim.cmd.cd(root)

local cmd, origin, refused = server.resolve(root .. '/Scripts/game.flet')
check(cmd == nil, 'a build planted in the folder is not started by default')
check(refused == planted, 'the refused build is reported, so the user can be told why')
check(server.find_on_path('froglet-lsp') == nil, 'a relative or empty PATH entry (the current folder) is not searched')

vim.g.froglet_lsp_allow_repository_build = true
cmd, origin = server.resolve(root .. '/Scripts/game.flet')
check(cmd ~= nil and cmd[1] == 'dotnet' and cmd[2] == planted, 'the user may allow repository builds in their own config')
check(origin == 'repository build', 'origin names the repository build')
vim.g.froglet_lsp_allow_repository_build = nil

vim.g.froglet_lsp_path = '/home/me/froglet-lsp'
cmd, origin = server.resolve(root .. '/Scripts/game.flet')
check(cmd ~= nil and cmd[1] == '/home/me/froglet-lsp', "the user's own path wins")
vim.g.froglet_lsp_path = nil

local installed = vim.fn.tempname()
write(installed .. '/froglet-lsp', '#!/bin/sh\n')
vim.fn.setfperm(installed .. '/froglet-lsp', 'rwx------')
vim.env.PATH = installed .. ':/usr/bin:/bin'
cmd, origin = server.resolve(root .. '/Scripts/game.flet')
check(cmd ~= nil and cmd[1] == installed .. '/froglet-lsp', 'an installed server is found by its absolute path, before any build')

write(installed .. '/frog', '#!/bin/sh\n')
vim.fn.setfperm(installed .. '/frog', 'rwx------')
cmd, origin = server.resolve(root .. '/Scripts/game.flet')
check(vim.deep_equal(cmd, { installed .. '/frog', 'lsp', '--stdio' }), 'native frog takes precedence on PATH')
vim.env.FROGLET_LSP = '/opt/frog-next'
cmd, origin = server.resolve(root .. '/Scripts/game.flet')
check(vim.deep_equal(cmd, { '/opt/frog-next', 'lsp', '--stdio' }), 'an explicit self-build takes precedence')

check(server.working_directory() == (vim.uv or vim.loop).os_homedir(), 'the server starts in the home folder, not the opened one')
check(vim.fn.filereadable(root .. '/marker') == 0, 'nothing the folder planted ran')

vim.cmd.cd(repository)
vim.fn.delete(root, 'rf')
vim.fn.delete(installed, 'rf')
if failures > 0 then
  print(failures .. ' failure(s)')
  vim.cmd('cquit 1')
end
print('all trust checks passed')
vim.cmd('qall!')
