-- From the repository root: lua Editors/Neovim/test/language_patterns.lua
-- Exercise the plugin callbacks without a Neovim installation or a language server.
package.path = "Editors/Neovim/lua/?.lua;" .. package.path
local patterns = require("froglet.language_patterns")
for _, bad in ipairs({
  "../a.t", "x/../a.t", "x/./a.t", "/abs.t", "C:/bad.t", "x\\y.t", "x//*.t",
  "x/*/a.t", "x/**/a.t", "**/a.t", "x/a*.t", "x/*", "x/[ab].t", "x/{a,b}.t", "x/?.t",
  "x/\na.t", "x/*.flet", "x/abc.pad", "x/*.*", "x/", 42, string.rep("a", 511) .. ".t",
  string.rep("🐸", 256) .. ".t", "x/*." .. string.rep("a", 65),
}) do
  assert(not patterns.selector(bad), tostring(bad))
end
assert(patterns.selector("**/*.TEMP") == "*.temp")
assert(patterns.selector(string.rep("🐸", 255) .. ".t"))
assert(patterns.relative("C:\\Project\\", "C:\\Project\\Old\\a.t") == "Old/a.t")

local detect, path, attached
local callbacks = {}
vim = {
  deepcopy = function(list) return { (table.unpack or unpack)(list) } end,
  tbl_contains = function(list, value)
    for _, item in ipairs(list) do if item == value then return true end end
    return false
  end,
  tbl_filter = function(keep, list)
    local result = {}
    for _, item in ipairs(list) do if keep(item) then table.insert(result, item) end end
    return result
  end,
  fn = { has = function() return 1 end },
  fs = {
    normalize = function(name) return name end,
    dirname = function(name) return name:match("^(.*)/") end,
    find = function(_, opts)
      if opts.path:find("/rooms/separate", 1, true) then return { "/game/rooms/separate/project.pad" } end
      return {}
    end,
  },
  api = {
    nvim_get_hl = function() return {} end,
    nvim_set_hl = function() end,
    nvim_list_bufs = function() return {} end,
    nvim_buf_get_name = function() return path end,
    nvim_create_augroup = function(name) return name end,
    nvim_create_autocmd = function(event, options)
      assert(event == "FileType")
      callbacks[options.group] = options
    end,
  },
  filetype = { add = function(spec)
    assert(not next(spec.extension or {}), "project extensions must not be global")
    for _, rule in pairs(spec.pattern) do
      assert(rule[2].priority > 0)
      detect = rule[1]
    end
  end },
  lsp = { buf_attach_client = function(_, id)
    assert(not attached, "two clients claimed the same buffer")
    attached = id
  end },
}

local languages = require("froglet.languages")
local function client(id, root)
  return { id = id, root_dir = root, is_stopped = function(self) return self.stopped end }
end
local function entry(id, pattern)
  return { editorLanguage = id, analyzer = "workbench", match = { patterns = { pattern } } }
end
local answer = { languages = {
  entry("report", "Old/log/top.t"), entry("report", "root.t"), entry("direct", "Old/log/*.t"),
  entry("archive", "Old/**/*.t"), entry("deeper", "Old/log/**/*.t"),
  { editorLanguage = "base", analyzer = "workbench", match = { extensions = { ".t" } } },
} }
assert(#languages.apply(answer, nil) == 0, "project rules require a root")
local first = client(1, "/work/[demo]")
languages.apply(answer, first)
local function expect(file, wanted, owner)
  path, attached = file, nil
  local actual = detect(path)
  assert(actual == wanted, file .. ": " .. tostring(actual) .. " instead of " .. tostring(wanted))
  for _, options in pairs(callbacks) do
    -- Simulate a manually set filetype too: it must not attach an unrelated client.
    if options.pattern == (actual or "report") then options.callback({ buf = 1 }) end
  end
  assert(attached == owner, file .. ": attached client " .. tostring(attached))
end
local root = "/work/[demo]/"
expect(root .. "Old/log/top.T", "report", 1)
expect(root .. "Old/log/Top.t", "direct", 1)
expect(root .. "Old/log/deep/more/a.T", "deeper", 1)
expect(root .. "Old/a.t", "archive", 1)
expect(root .. "root.t", "report", 1)
expect(root .. "sub/root.t", "base", 1)
expect(root .. "sub/Old/a.t", "base", 1)
expect("/work/[demo]-copy/Old/log/top.t", nil)
expect(root .. "../outside/root.t", nil)
expect(root .. "Old/log/top.txt", nil)

local second = client(2, root .. "nested")
languages.apply({ languages = { entry("report", "other.t") } }, second)
expect(root .. "nested/other.t", "report", 2)
expect(root .. "nested/root.t", nil)
expect(root .. "root.t", "report", 1)
second.stopped = true
expect(root .. "nested/other.t", "base", 1)
local replacement = client(3, root .. "nested")
languages.apply({ languages = { entry("report", "new.t") } }, replacement)
expect(root .. "nested/other.t", nil)
expect(root .. "nested/new.t", "report", 3)
first.stopped = true
expect(root .. "root.t", nil)

-- A package that owns just two paths, with no suffix fallback. The first equal selector wins.
local game = client(4, "/game")
languages.apply({ languages = {
  entry("report", "inn.TALE"), entry("report", "rooms/**/*.tale"), entry("second", "inn.tale"),
} }, game)
expect("/game/inn.tale", "report", 4)
expect("/game/Inn.tale", nil)
expect("/game/other.tale", nil)
expect("/game/rooms/a.TALE", "report", 4)
expect("/game/rooms/sub/a.tale", "report", 4)
expect("/game/rooms2/a.tale", nil)
expect("/game/rooms/separate/a.tale", nil)
expect("/game-copy/rooms/a.tale", nil)
languages.apply({ languages = { entry("report", "other.tale") } }, game)
expect("/game/inn.tale", nil)
expect("/game/other.tale", "report", 4)
game.workspace_folders = { { uri = "file:///game" }, { uri = "file:///other" } }
languages.apply({ languages = { entry("report", "other.tale") } }, game)
expect("/game/other.tale", nil)
expect("/other/other.tale", nil)
local toy = languages.extra_languages({ languages = {
  { editorLanguage = "toy", analyzer = "declarative", match = { patterns = { "*.toy.txt", "prefix*suffix" } } },
} })[1]
assert(#toy.patterns == 2 and #toy.project_patterns == 0)
print("Project language selectors and client attachment passed")
