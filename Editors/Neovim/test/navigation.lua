-- Go to definition on natives, end to end in a headless Neovim with this plugin and the repository's server:
-- `gd` (vim.lsp.buf.definition) on `print` and on a List member opens the declaration line of the .fleti
-- contract, the opened contract attaches to the server without diagnostics and is read-only (`nomodifiable`),
-- references from it reach the workspace, and a contract the project writes itself stays editable.
--
-- Run from the repository root, after building the server:
--   dotnet build Tools/FrogletLanguageServer/FrogletLanguageServer.csproj
--   nvim --headless --clean -l Editors/Neovim/test/navigation.lua
local repository = vim.fn.getcwd()
vim.opt.runtimepath:prepend(repository .. '/Editors/Neovim')
-- Detection is already on when -l runs; toggling it sources this plugin's ftdetect (.flet and .fleti).
vim.cmd('filetype off')
vim.cmd('filetype on')
vim.env.FROGLET_LSP = vim.env.FROGLET_LSP
  or (repository .. '/Tools/FrogletLanguageServer/bin/Debug/net10.0/FrogletLanguageServer.dll')

local failures = 0
local function check(condition, message)
  if condition then
    print('ok   ' .. message)
  else
    failures = failures + 1
    print('FAIL ' .. message)
  end
end

-- A project outside the repository, as a user's would be.
local project = vim.fn.tempname()
vim.fn.mkdir(project, 'p')
vim.fn.writefile({ 'include std', 'include garden' }, project .. '/froglet.fletproj')
vim.fn.writefile({
  'List<Int> numbers = [1, 2, 3]',
  'numbers.add(4)',
  'print("count:", numbers.length)',
  'var flowers = bloom()',
}, project .. '/main.flet')
-- A contract this project writes itself: it must stay editable.
vim.fn.mkdir(project .. '/interfaces', 'p')
vim.fn.writefile({ 'module garden;', '', 'native fun bloom(): Int;' }, project .. '/interfaces/garden.fleti')
vim.cmd('cd ' .. project)

local command = require("froglet.server").command_for(vim.env.FROGLET_LSP)
if vim.env.FROGLET_NAV_LOG then vim.list_extend(command, { "--log-level", "debug", "--log-file", vim.env.FROGLET_NAV_LOG }) end
vim.lsp.config("froglet_lsp", { cmd = command })
vim.lsp.enable('froglet_lsp')
vim.cmd('edit ' .. project .. '/main.flet')
local main = vim.api.nvim_get_current_buf()

-- Attached is not enough: requests wait until `initialize` has answered with the server's capabilities.
local attached = vim.wait(30000, function()
  local client = vim.lsp.get_clients({ bufnr = main, name = 'froglet_lsp' })[1]
  -- The server registers its features dynamically, so ask the client rather than the static capabilities.
  return client ~= nil and client.initialized and client:supports_method('textDocument/definition', main)
end, 100)
check(attached, 'the server attaches to main.flet')

-- Places the cursor on a word of main.flet and runs `gd` the way a user does, then reports where it landed.
local function go_to_definition(line, word)
  vim.api.nvim_set_current_buf(main)
  local text = vim.api.nvim_buf_get_lines(main, line - 1, line, false)[1]
  local column = assert(text:find(word, 1, true), word) - 1
  vim.api.nvim_win_set_cursor(0, { line, column + 1 })
  vim.lsp.buf.definition()
  vim.wait(15000, function() return vim.api.nvim_get_current_buf() ~= main end, 50)
  local buffer = vim.api.nvim_get_current_buf()
  local row = vim.api.nvim_win_get_cursor(0)[1]
  return vim.api.nvim_buf_get_name(buffer), vim.api.nvim_buf_get_lines(buffer, row - 1, row, false)[1] or '', buffer, row
end

-- The `native type X {` block a contract line belongs to.
local function owner(buffer, row)
  for index = row, 1, -1 do
    local text = vim.api.nvim_buf_get_lines(buffer, index - 1, index, false)[1]
    local name = text:match('^native%s+type%s+(%w+)')
    if name then return name end
  end
end

local name, text, contract, row = go_to_definition(3, 'print')
check(name:match('interfaces/std%.fleti$') ~= nil, 'gd on print opens std.fleti (' .. name .. ')')
check(text:match('^native fun print%(') ~= nil, 'the cursor is on its declaration line: ' .. text)
local print_row = row

name, text, contract, row = go_to_definition(2, 'add')
check(text:match('native fun add%(') ~= nil and owner(contract, row) == 'List',
  'gd on numbers.add lands on List.add: ' .. text .. ' (in ' .. (owner(contract, row) or 'no type') .. ')')

-- The contract is a Froglet buffer attached to the same server, with no Froglet syntax errors on it.
check(vim.bo[contract].filetype == 'froglet', 'the contract has the froglet filetype')
vim.wait(10000, function() return #vim.lsp.get_clients({ bufnr = contract, name = 'froglet_lsp' }) > 0 end, 100)
check(#vim.lsp.get_clients({ bufnr = contract, name = 'froglet_lsp' }) > 0, 'the server attaches to the contract')
check(#vim.lsp.get_clients({ name = 'froglet_lsp' }) == 1, 'the contract joins the project\'s server rather than starting another')
vim.wait(3000)
check(#vim.diagnostic.get(contract) == 0, 'no diagnostics on the contract (' .. #vim.diagnostic.get(contract) .. ')')

-- The bundled std contract is not the user's: the buffer refuses changes.
vim.wait(5000, function() return not vim.bo[contract].modifiable end, 50)
check(not vim.bo[contract].modifiable and vim.bo[contract].readonly, 'the std contract is readonly and nomodifiable')
local refused = not pcall(vim.api.nvim_buf_set_lines, contract, 0, 0, false, { '// edited' })
check(refused and not vim.bo[contract].modified, 'an edit of the std contract is refused: ' ..
  tostring(vim.b[contract].froglet_contract_reason))

-- References from the contract's `native fun print` reach main.flet.
local client = vim.lsp.get_clients({ bufnr = contract, name = 'froglet_lsp' })[1]
local declaration = vim.api.nvim_buf_get_lines(contract, print_row - 1, print_row, false)[1]
local response = client and client:request_sync('textDocument/references', {
  textDocument = { uri = vim.uri_from_bufnr(contract) },
  position = { line = print_row - 1, character = assert(declaration:find('print', 1, true)) },
  context = { includeDeclaration = true },
}, 15000, contract)
local uses = {}
for _, location in ipairs(response and response.result or {}) do
  table.insert(uses, vim.fn.fnamemodify(vim.uri_to_fname(location.uri), ':t') .. ':' .. (location.range.start.line + 1))
end
check(vim.tbl_contains(uses, 'main.flet:3'), 'references from the contract: ' .. table.concat(uses, ', '))

-- The project's own contract opens as an ordinary, editable buffer.
name, text, contract = go_to_definition(4, 'bloom')
check(name:match('interfaces/garden%.fleti$') ~= nil, 'gd on bloom opens the project\'s own contract')
vim.wait(10000, function() return #vim.lsp.get_clients({ bufnr = contract, name = 'froglet_lsp' }) > 0 end, 100)
vim.wait(1500)
check(vim.bo[contract].modifiable and not vim.bo[contract].readonly, 'the project\'s own contract stays modifiable')
check(pcall(vim.api.nvim_buf_set_lines, contract, 0, 0, false, { '// edited by the project' }), 'it accepts an edit')

vim.fn.delete(project, 'rf')
print(failures == 0 and 'PASSED' or ('FAILED: ' .. failures))
vim.cmd(failures == 0 and 'qall!' or 'cquit! 1')
