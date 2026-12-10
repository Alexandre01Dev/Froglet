-- :FrogletRun and the nvim-dap configurations: the frog command of each backend, and the adapter registration.
--
-- Run from the repository root:
--   nvim --headless --clean -l Editors/Neovim/test/run.lua
local repository = vim.fn.getcwd()
vim.opt.runtimepath:prepend(repository .. '/Editors/Neovim')
local run = require('froglet.run')

local failures = 0
local function check(condition, message)
  if condition then
    print('ok   ' .. message)
  else
    failures = failures + 1
    print('FAIL ' .. message)
  end
end

local file = '/work/hello.flet'
local args, cwd = run.arguments(file, 'native')
check(vim.deep_equal(args, { 'run', file, '--native' }) and cwd == '/work', 'native runs frog run --native')
args = run.arguments(file, 'native-dev', { 'x' })
check(vim.deep_equal(args, { 'run', file, '--native', '--dev', '--', 'x' }), 'native-dev adds --dev and the program arguments')
check(vim.deep_equal(run.arguments(file, 'il'), { 'run', file, '--il' }), 'il runs frog run --il')
check(vim.deep_equal(run.arguments(file, 'vm'), { 'run', file, '--vm' }), 'vm runs frog run --vm')
check(vim.deep_equal(run.arguments(file, 'web'), { 'build', '--target', 'web', file }), 'web builds with frog build --target web')
args, cwd = run.arguments('/work/game/project.pad', 'native')
check(vim.deep_equal(args, { 'run', '--native' }) and cwd == '/work/game', 'a project runs from its folder without a file')
check(not pcall(run.arguments, file, 'jvm'), 'an unknown backend is refused')
check(not pcall(run.arguments, '/work/game/project.pad', 'web'), 'the web build needs a .flet file')

-- frog comes from the user's settings first.
vim.g.froglet_cli_path = '/opt/frog/frog.dll'
local frog, origin = run.find_frog(file)
check(vim.deep_equal(frog, { 'dotnet', '/opt/frog/frog.dll' }) and origin == 'vim.g.froglet_cli_path', 'a .dll setting runs through dotnet')

local fake = { adapters = {}, configurations = {} }
check(run.setup_dap(fake), 'setup_dap registers with nvim-dap')
local adapter
fake.adapters.froglet(function(value) adapter = value end, { program = file })
check(adapter and adapter.command == 'dotnet' and vim.deep_equal(adapter.args, { '/opt/frog/frog.dll', 'debug' }),
  'the adapter is frog debug')
local backends = vim.tbl_map(function(configuration) return configuration.backend or 'vm' end, fake.configurations.froglet)
check(vim.deep_equal(backends, { 'vm', 'il', 'native', 'native', 'web' }), 'one configuration per backend, the VM first')
check(not run.setup_dap(nil) or package.loaded.dap ~= nil, 'without nvim-dap, setup_dap does nothing')

run.create_commands()
check(vim.fn.exists(':FrogletRun') == 2, ':FrogletRun exists')

if failures > 0 then
  print(failures .. ' failure(s)')
  os.exit(1)
end
print('all run checks passed')
