-- Run from the repository root with: nvim --headless --clean -l Editors/Neovim/test/moss.lua
local root = vim.fn.getcwd() .. '/Editors/Neovim'
vim.opt.runtimepath:prepend(root)
vim.cmd('filetype off')
vim.cmd('filetype on')
vim.cmd('syntax on')

local function open(name, lines)
  vim.cmd('enew!')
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

open('test.flet', { 'class Example {', '  var x = 1', '}' })
assert(vim.bo.filetype == 'froglet', vim.bo.filetype)
assert(vim.b.current_syntax == 'froglet', tostring(vim.b.current_syntax))
assert(group(1, 'class') == 'frogletKeyword')
print('MOSS and Froglet filetype/syntax checks passed')
vim.cmd('qa!')
