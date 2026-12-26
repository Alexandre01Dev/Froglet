-- The language registry in Neovim (LILYFRAME_FLETX_MOSS_PLAN.md §4): every file of the shared corpus
-- (Editors/Languages/<id>/corpus/expect.json) gets the filetype its editor language says, .fletx reads as Froglet,
-- the LSP configuration attaches to every served filetype, and a language package no plugin knows (the toy package of
-- Editors/VSCode/test/fixtures/languages) is adopted from a froglet/languages answer: filetype, colours, attach.
-- Run from the repository root with: nvim --headless --clean -l Editors/Neovim/test/languages.lua
local root = vim.fn.getcwd()
vim.opt.runtimepath:prepend(root .. '/Editors/Neovim')
vim.cmd('filetype off')
vim.cmd('filetype on')
vim.cmd('syntax on')

local failures = {}
local function check(condition, message)
  if not condition then
    table.insert(failures, message)
  end
end

local function read_json(path)
  return vim.json.decode(table.concat(vim.fn.readfile(path), '\n'))
end

-- The editor language of the corpus as a Neovim filetype: an interface is read as Froglet.
local filetype_of = { ['froglet-interface'] = 'froglet' }

local corpus_files = 0
for _, expect in ipairs(vim.fn.glob(root .. '/Editors/Languages/*/corpus/expect.json', false, true)) do
  for name, expected in pairs(read_json(expect).files) do
    corpus_files = corpus_files + 1
    local detected = vim.filetype.match({ filename = '/work/' .. name })
    local wanted = filetype_of[expected.editorLanguage] or expected.editorLanguage
    check(detected == wanted, ('%s: filetype %s, expected %s'):format(name, tostring(detected), wanted))
  end
end
check(corpus_files >= 10, 'the corpus has ' .. corpus_files .. ' files')
check(vim.filetype.match({ filename = '/work/project.pad' }) == 'fletproj', 'project.pad is fletproj')
check(vim.filetype.match({ filename = '/work/other.pad' }) == 'fletproj', '.pad is fletproj')
check(vim.filetype.match({ filename = '/work/froglet.fletproj' }) == 'fletproj', 'the legacy froglet.fletproj is fletproj')
check(vim.filetype.match({ filename = '/work/std.fleti' }) == 'froglet', '.fleti is froglet')

-- .fletx reads as Froglet until its markup exists.
vim.cmd('enew!')
vim.api.nvim_buf_set_name(0, 'Card.fletx')
vim.api.nvim_buf_set_lines(0, 0, -1, false, { 'class Card {', '  var x = 1', '}' })
vim.cmd('filetype detect')
check(vim.bo.filetype == 'fletx', 'Card.fletx filetype ' .. vim.bo.filetype)
check(vim.b.current_syntax == 'fletx', 'fletx syntax ' .. tostring(vim.b.current_syntax))
check(vim.fn.synIDattr(vim.fn.synID(1, 1, 1), 'name') == 'frogletKeyword', 'fletx colours Froglet keywords')

-- The LSP configuration serves every analysed filetype of the registry.
local config = dofile(root .. '/Editors/Neovim/lsp/froglet_lsp.lua')
for _, filetype in ipairs({ 'froglet', 'fletx', 'moss' }) do
  check(vim.tbl_contains(config.filetypes, filetype), 'froglet_lsp serves ' .. filetype)
end
check(not vim.tbl_contains(config.filetypes, 'json'), 'froglet_lsp does not take json')
check(type(config.on_init) == 'function', 'froglet_lsp asks the server for its languages')

-- MOSS's own token types fall back to their superTypes.
local function link_of(group)
  return vim.api.nvim_get_hl(0, { name = group, link = true }).link
end
check(link_of('@lsp.type.styleName') == '@lsp.type.class', 'styleName shows as a class')
check(link_of('@lsp.type.designToken') == '@lsp.type.variable', 'designToken shows as a variable')

-- The files of other languages that a program can name are followed under the client's root, and no others.
do
  local folder = vim.fs.normalize(vim.fn.tempname())
  vim.fn.mkdir(folder .. '/native', 'p')
  -- Neovim names a buffer by its real path, which a Mac's temporary folder is not.
  folder = vim.fs.normalize((vim.uv or vim.loop).fs_realpath(folder))
  vim.fn.writefile({ 'int one(void);' }, folder .. '/native/one.h')
  vim.fn.writefile({ 'int two(void);' }, folder .. '/two.txt')
  local attached = {}
  local attach, is_attached = vim.lsp.buf_attach_client, vim.lsp.buf_is_attached
  vim.lsp.buf_attach_client = function(bufnr, id)
    attached[vim.fn.fnamemodify(vim.api.nvim_buf_get_name(bufnr), ':t')] = id
    return true
  end
  vim.lsp.buf_is_attached = function() return false end
  require('froglet.languages').follow({ id = 77, root_dir = folder, is_stopped = function() return false end })
  vim.cmd('edit ' .. folder .. '/native/one.h')
  check(vim.bo.filetype ~= 'froglet', 'one.h keeps its own filetype')
  vim.cmd('edit ' .. folder .. '/two.txt')
  check(attached['one.h'] == 77, 'an open one.h under the root is sent to the server')
  check(attached['two.txt'] == nil, 'two.txt is not')
  vim.lsp.buf_attach_client, vim.lsp.buf_is_attached = attach, is_attached
end

-- A package the plugin does not know, as froglet-lsp reports it.
local toy = read_json(root .. '/Editors/VSCode/test/fixtures/languages/.froglet/languages/toy/language.json')
local languages = require('froglet.languages')
local answer = {
  schemaVersion = 1,
  languages = {
    { id = 'froglet', editorLanguage = 'froglet', analyzer = 'froglet', match = { extensions = { '.flet' } } },
    { id = 'draft', editorLanguage = 'draft', analyzer = 'none', match = { extensions = { '.draft' } } },
    { id = 'evil', editorLanguage = 'evil', analyzer = 'declarative', match = { filenames = { '../x' }, patterns = { 'a/*' } } },
    {
      id = toy.id, editorLanguage = toy.id, analyzer = toy.analyzer, match = toy.match,
      semanticTokenTypes = toy.semanticTokenTypes, source = 'workspace',
    },
  },
}
local added = languages.apply(answer, nil)
local added_ids = vim.tbl_map(function(extra) return extra.filetype end, added)
check(vim.deep_equal(added_ids, { 'toy' }), 'added ' .. vim.inspect(added_ids))
check(vim.filetype.match({ filename = '/work/story.toy' }) == 'toy', 'story.toy is toy')
check(vim.filetype.match({ filename = '/work/notes.toy.txt' }) == 'toy', 'notes.toy.txt is toy (pattern)')
check(vim.filetype.match({ filename = '/work/notes.draft' }) == nil, 'an unanalysed language is not adopted')
check(vim.filetype.match({ filename = '/work/x' }) ~= 'evil', 'a file name with a folder is refused')
check(vim.tbl_contains(languages.filetypes, 'toy'), 'the server is attached to toy buffers')
check(link_of('@lsp.type.toyRune') == '@lsp.type.keyword', 'toyRune shows as a keyword')
check(#languages.apply(answer, nil) == 0, 'a second answer adds nothing')

-- Check the actual vim.filetype callback as well as the standalone path tests.
local project = { id = 81, root_dir = root, is_stopped = function() return false end }
languages.apply({ languages = {
  { editorLanguage = 'archive', analyzer = 'workbench', match = { patterns = { 'old/**/*.temps' } } },
  { editorLanguage = 'direct', analyzer = 'workbench', match = { patterns = { 'old/*.temps' } } },
  { editorLanguage = 'report', analyzer = 'workbench', match = { patterns = { 'old/report.temps' } } },
} }, project)
check(vim.filetype.match({ filename = root .. '/old/report.TEMPS' }) == 'report', 'exact file wins')
check(vim.filetype.match({ filename = root .. '/old/today.temps' }) == 'direct', 'direct folder wins')
check(vim.filetype.match({ filename = root .. '/old/log/today.temps' }) == 'archive', 'recursive rule')
check(vim.filetype.match({ filename = root .. '-copy/old/report.temps' }) == nil, 'outside the client root')

if #failures > 0 then
  io.stderr:write('Language registry checks failed:\n  ' .. table.concat(failures, '\n  ') .. '\n')
  vim.cmd('cquit 1')
end
print(('Language registry checks passed (%d corpus files)'):format(corpus_files))
vim.cmd('qa!')
