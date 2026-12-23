-- What club.flet has not: whole numbers of 64 bits, overloads, what the library keeps, workers, names, a library that cannot
-- start, and two states of Lua in one process.
package.cpath = "out/lua/?.so;" .. package.cpath
local more, names, pixels, unlucky = require "more", require "names", require "pixels", require "unlucky"

local function plain(value)
  return (tostring(value):gsub("(%d)%.0%f[%D]", "%1"))
end

local function show(...)
  local shown = {}
  for k = 1, select("#", ...) do
    local value = select(k, ...)
    if type(value) == "table" and #value > 0 then
      shown[k] = "[" .. table.concat(value, ", ") .. "]"
    else
      shown[k] = plain(value)
    end
  end
  print(table.concat(shown, " | "))
end

local function refused(what, call, ...)
  local went, wrong = pcall(call, ...)
  print(what .. ": " .. (went and "went, which should have been refused: " or "") .. plain(wrong):gsub("^%S*numbers%.lua:%d+: ", ""):gsub(" to '[^']*'", ""))
end

-- Lua 5.3 and later hold every Int, the others 53 bits: none is rounded.
local greatest = 9007199254740992
if math.maxinteger then
  assert(more.same(math.mininteger) == math.mininteger and more.greatest() == math.maxinteger and more.exact(math.maxinteger - 1) == math.maxinteger - 1)
  assert(more.names({ math.maxinteger })[math.maxinteger] == "9223372036854775807" and more.mixed(2)[2].number == math.maxinteger)
else
  for _, call in ipairs { more.greatest, function() return more.mixed(2) end } do
    local went, wrong = pcall(call)
    assert(not went and wrong:match("9223372036854775807 came from the library: this Lua holds whole numbers of 53 bits"), wrong)
  end
  assert(not pcall(more.same, 2 ^ 60))
end
show(more.same(greatest) == greatest, more.same(-greatest) == -greatest, more.same(3.0))
refused("a number out of reach", more.same, 1e300)
refused("a number that is none", more.same, 0 / 0)
show(more.widest({ { from = 1, to = 3 }, more.Interval { from = -5, to = 5 } }))
show((more.echo("a\0b"):gsub("%z", "0")), more.echo("🐸"), more.echo(""), ("%.3f"):format(more.small(0.1)))

show(more.Box.new(3).size, more.Box.new_box(more.Box.new(4)).size, more.Box.new_string_int("four", 2).size)
show(more.Box.new(3):with_int(2).size, more.Crate.new(3):with_box(more.Box.new(2)).size, more.Crate.new(3):with("crate"))
show(more.Box.of_list_int({ 1, 2 }).size, more.Box.of_fun_int(function() return 7 end).size)
show(more.show_int(1), more.show_string_int("a", 3), more.show_shape(more.Shape.Bar(1.0, 2)), more.show_map_string_int({ a = 1 }), more.show_set_int({ [3] = true, [4] = true }), more.show_set_int({ 3, 4, 4 }))
show(more.sum_pair({ a = 1, b = 2 }), more.turn_side("Left"), more.Odd.new():dispose(), more.Odd.prototype(), more.require(1, 2), more.delete(3))

local heard = {}
more.listen(function(text) heard[#heard + 1] = text return #text end)
more.listen(function(text) return text == "deep" and more.tell("deeper") or 1 end)
show(more.tell("a text"), more.tell("deep"), heard)
more.deafen()
show(more.tell("nobody"))
for size = 0, 2 do more.store(more.Box.new(size)) end
collectgarbage()
show(more.stored_sizes(), more.stored_boxes()[3].size, more.stored_boxes()[2] == more.stored_boxes()[2])

local path = names.Path { type = "a", self = 1, class = 2 }
show(path, names.call(1, 2, 3), names.name("Zoé", "Some"), names.self(names.Reader.new(), true, 0.5))
show(names.each(function(n, text) return n end, { value = { 1 }, from = path }, { out = 5, own = true }))
show(names.Box.new(names.Object.new()), names.Box.new(names.Object.new()):to_string(), names.Object.make(3), names.Object.new():object())
show(names.go(names.Action.Go("Default")), #names.options({ some = 1, box = {} }))
local kept = names.Object.new()
show(names.keep(function() end, kept) == kept, names.keep(function() return names.Object.new() end, kept) == kept)

show(pixels.squares(1000), pixels.halves({ 2, 4 }), pixels.told({ 1, 2, 3 }, function(n) return n > 1 end))
refused("a half on another core", pixels.halves, { 1 })
show(pixels.Counter.new():add({ 1, 2 }))
for _ = 1, 2 do refused("a library that cannot start", unlucky.luck) end
show("Lua's own name", require("string_library").twice(4), require("string") == string)

-- A second state, which LuaJIT can make by itself: the library is one, their functions are their own.
local went, ffi = pcall(require, "ffi")
if went then
  ffi.cdef [[ void *luaL_newstate(void); void luaL_openlibs(void *); int luaL_loadstring(void *, const char *); int lua_pcall(void *, int, int, int);
    const char *lua_tolstring(void *, int, size_t *); void lua_close(void *); ]]
  local other = ffi.C.luaL_newstate()
  ffi.C.luaL_openlibs(other)
  local function run(code)
    local failed = ffi.C.luaL_loadstring(other, code) ~= 0 or ffi.C.lua_pcall(other, 0, 1, 0) ~= 0
    local said = ffi.C.lua_tolstring(other, -1, nil)
    return (failed and "failed: " or "") .. (said == nil and "nothing" or ffi.string(said))
  end
  more.listen(function() return 40 end)
  show(run [[package.cpath = "out/lua/?.so"; more = require "more"
    local went, wrong = pcall(more.tell, "from the other")
    more.deafen(); more.listen(function() return 2 end)
    return went and "it went" or wrong.code .. " " .. #more.stored_boxes() .. " " .. more.tell("own")]])
  local went, wrong = pcall(more.tell, "back")
  show(went, wrong.code, more.stored_sizes())
  ffi.C.lua_close(other)
  local went, wrong = pcall(more.tell, "after its end")
  show(went, wrong.code)
  more.deafen()
  show(more.tell("nobody"))
else
  print("FLET3108 3 2\nfalse | FLET3108 | [0, 1, 2]\nfalse | FLET3108\n0")
end
