-- Run from the repository root with: nvim --headless --clean -l Editors/Neovim/test/moss.lua
local root = vim.fn.getcwd() .. '/Editors/Neovim'
vim.opt.runtimepath:prepend(root)
vim.cmd('filetype off')
vim.cmd('filetype on')
vim.cmd('syntax on')

local function open(name, lines, mode)
  vim.cmd('enew!')
  if mode then vim.b.moss_mode = mode end
  vim.api.nvim_buf_set_name(0, name)
  vim.api.nvim_buf_set_lines(0, 0, -1, false, lines)
  vim.cmd('filetype detect')
end

local function group(line, needle)
  local text = vim.api.nvim_buf_get_lines(0, line - 1, line, false)[1]
  local col = assert(text:find(needle, 1, true), needle)
  return vim.fn.synIDattr(vim.fn.synID(line, col, 1), 'name')
end

open('test.moss', {
  '// typed style',
  'tokens {',
  '  space.md: 16px',
  '}',
  'style card extends page {',
  '  :hover { color: #FFFFFF }',
  '  @compact {',
  '    padding: space.md',
  '    :focus { outline: 2px #4CC2FF }',
  '  }',
  '}',
  'style panel {',
  '  padding: 2rem',
  '}',
  '/* CSS */',
  '@media (min-width: 20rem) {',
  '  .card:hover { --gap: 1rem; color: var(--ink); background: url(https://example.test/a.png); }',
  '}',
  'a { content: style(); }',
})
assert(vim.bo.filetype == 'moss', vim.bo.filetype)
assert(vim.b.current_syntax == 'moss', tostring(vim.b.current_syntax))
for _, case in ipairs({
  {1, '//', 'mossLineComment'}, {2, 'tokens', 'mossDeclaration'},
  {3, 'space.md', 'mossProperty'}, {3, '16px', 'mossNumber'},
  {5, 'style', 'mossDeclaration'}, {5, 'card', 'mossStyleName'},
  {5, 'extends', 'mossExtends'}, {6, ':hover', 'mossState'},
  {6, '#FFFFFF', 'mossColor'}, {7, '@compact', 'mossAtRule'},
  {8, 'space.md', 'mossToken'}, {9, ':focus', 'mossState'},
  {12, 'style', 'mossDeclaration'}, {13, '2rem', 'mossNumber'}, {15, '/*', 'mossBlockComment'},
}) do
  local actual = group(case[1], case[2])
  assert(actual == case[3], ('%s: expected %s, got %s'):format(case[2], case[3], actual))
end
assert(group(16, '@media'):match('^css'), 'CSS at-rule should use CSS syntax')
assert(group(17, '.card'):match('^css'), 'CSS selector should use CSS syntax')
assert(group(17, '//example') ~= 'mossLineComment', 'CSS URL must not become a line comment')
assert(group(19, 'style') ~= 'mossDeclaration', 'CSS style() is not a typed declaration')

-- CSS is selected before FileType/Syntax and never loads the MOSS overlay.
vim.g.moss_mode = 'css'
assert(vim.filetype.match({ filename = 'unopened.moss' }) == 'css')
open('css.moss', {
  'style card { background: url( //cdn.example.test/a.svg); content: "// string"; }',
  'tokens {}',
  'breakpoints {}',
  ':root { --raw: alpha // beta; }',
})
assert(vim.bo.filetype == 'css', vim.bo.filetype)
assert(vim.b.current_syntax == 'css', tostring(vim.b.current_syntax))
for _, case in ipairs({ {1, 'style'}, {2, 'tokens'}, {3, 'breakpoints'} }) do
  assert(not group(case[1], case[2]):match('^moss'), case[2] .. ' received MOSS highlighting')
end
for _, case in ipairs({ {1, '//cdn'}, {1, '// string'}, {4, '// beta'} }) do
  local actual = group(case[1], case[2])
  assert(not actual:lower():find('comment', 1, true), case[2] .. ' became ' .. actual)
  assert(not actual:match('^moss'), case[2] .. ' received MOSS highlighting')
end

-- A buffer-local choice wins over the global default in either direction.
open('typed-override.moss', { 'style card {', '  color: #fff', '}' }, 'typed')
assert(vim.bo.filetype == 'moss' and group(1, 'style') == 'mossDeclaration')
vim.g.moss_mode = 'typed'
open('css-override.moss', { 'tokens {}', 'style card { color: red }' }, 'css')
assert(vim.bo.filetype == 'css' and vim.b.current_syntax == 'css')
assert(not group(1, 'tokens'):match('^moss'))

-- An already open buffer can switch explicitly in both directions.
vim.b.moss_mode = 'typed'
vim.bo.filetype = 'moss'
assert(vim.b.current_syntax == 'moss' and group(1, 'tokens') == 'mossDeclaration')
vim.b.moss_mode = 'css'
vim.bo.filetype = 'css'
assert(vim.b.current_syntax == 'css' and not group(1, 'tokens'):match('^moss'))

-- A buffer-local setting in BufReadPre precedes normal filetype detection.
local filename = vim.fn.tempname() .. '-automatic-css.moss'
vim.fn.writefile({ 'tokens {}' }, filename)
vim.api.nvim_create_autocmd('BufReadPre', {
  pattern = '*-automatic-css.moss',
  callback = function(event) vim.b[event.buf].moss_mode = 'css' end,
})
vim.cmd('edit! ' .. vim.fn.fnameescape(filename))
assert(vim.bo.filetype == 'css' and vim.b.current_syntax == 'css')
vim.fn.delete(filename)

vim.g.moss_mode = 'css'
open('test.flet', { 'class Example {', '  var x = 1', '}' })
assert(vim.bo.filetype == 'froglet', vim.bo.filetype)
assert(vim.b.current_syntax == 'froglet', tostring(vim.b.current_syntax))
assert(group(1, 'class') == 'frogletKeyword')
print('MOSS and Froglet filetype/syntax checks passed')
vim.cmd('qa!')
