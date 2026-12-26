-- Project selectors from froglet/languages, with the precedence of FletModularity.languageOf.
-- Keep literal paths as table keys: no part of a server response becomes a Lua pattern.
local M = {}
local reserved = { [".flet"] = true, [".fletx"] = true, [".fleti"] = true, [".fletproj"] = true, [".pad"] = true }

function M.literal(name)
  return type(name) == "string" and name ~= "" and name ~= "." and name ~= ".."
    and not name:find("[/\\:*?%[%]{}%c]")
end

local function safe_path(path)
  return not path:find("//", 1, true) and not path:match("^/") and not path:match("/$")
    and not ("/" .. path .. "/"):find("/./", 1, true) and not ("/" .. path .. "/"):find("/../", 1, true)
end

-- Count UTF-16 units even on LuaJIT, where # measures bytes and there is no utf8 library.
local function too_long(text)
  if #text <= 512 then return false end
  if #text > 3 * 512 then return true end
  local _, continuation = text:gsub("[\128-\191]", "")
  local _, supplementary = text:gsub("[\240-\244]", "")
  return #text - continuation + supplementary > 512
end

-- Canonicalize only the extension. Accept literal paths, dir/*.ext and dir/**/*.ext.
function M.selector(pattern)
  if type(pattern) ~= "string" or too_long(pattern) or not safe_path(pattern)
      or pattern:find("[\\:?%[%]{}%z\1-\31]") then return end
  local stem, ext = pattern:match("^(.*)(%.[A-Za-z_][A-Za-z0-9_]*)$")
  if not ext or #ext > 65 or reserved[ext:lower()] then return end
  if stem == "**/*" then stem = "*" end
  if stem ~= "*" and stem:find("*", 1, true) then
    local folder = stem:match("^(.+)/%*%*/%*$") or stem:match("^(.+)/%*$")
    if not folder or folder:find("*", 1, true) then return end
  end
  return stem .. ext:lower()
end

-- Both paths are absolute and normalized by the editor. Include the separator in the root test.
function M.relative(root, path)
  local prefix = root:gsub("\\", "/"):gsub("/+$", "") .. "/"
  path = path:gsub("\\", "/")
  if path:sub(1, #prefix) == prefix then
    local relative = path:sub(#prefix + 1)
    if safe_path(relative) then return relative end
  end
end

function M.lookup(selectors, relative)
  local stem, ext = relative:match("^(.*)(%.[^./]+)$")
  if not ext then return end
  ext = ext:lower()
  local exact = selectors[stem .. ext]
  if exact then return exact end
  local folder = relative:match("^(.*)/")
  if folder then
    local direct = selectors[folder .. "/*" .. ext]
    if direct then return direct end
    while folder do
      local recursive = selectors[folder .. "/**/*" .. ext]
      if recursive then return recursive end
      folder = folder:match("^(.*)/")
    end
  end
  return selectors["*" .. ext]
end

return M
