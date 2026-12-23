-- Every kind of value of club.flet, from Lua: what goes and comes, what is refused, what is let go of. The same in every Lua.
package.cpath = "out/lua/?.so;" .. package.cpath
local club = require "club"
local unpack = table.unpack or unpack

-- Before Lua 5.3, 9.0 is written 9.
local function plain(value)
  return (tostring(value):gsub("(%d)%.0%f[%D]", "%1"))
end

local function show(...)
  local shown = {}
  for k = 1, select("#", ...) do shown[k] = plain((select(k, ...))) end
  print(table.concat(shown, " | "))
end

local function list(values, each)
  local shown = {}
  for k, value in ipairs(values) do shown[k] = plain(each and each(value) or value) end
  return "[" .. table.concat(shown, ", ") .. "]"
end

local function pairs_of(map)
  local shown = {}
  for key, value in pairs(map) do shown[#shown + 1] = plain(key) .. "=" .. (value == club.null and "null" or plain(value)) end
  table.sort(shown)
  return "{" .. table.concat(shown, ", ") .. "}"
end

local function refused(what, call, ...)
  local went, wrong = pcall(call, ...)
  -- What a function is called in an error of an argument, each Lua finds in its own way.
  wrong = plain(wrong):gsub("^main%.lua:%d+: ", ""):gsub(" to '[^']*'", ""):gsub("across a C%-call", "across C-call")
  print(what .. ": " .. (went and "went, which should have been refused: " or "") .. wrong)
end

show(#club._VERSION, club.area_float(3), club.area_float_float(2, 5), club.widths(-1, 2, 3, 4, 0.5, true))
show(club.greeting(), club.greeting("Zoé 🐸", 2, true, "ça va"), club.greeting(nil, nil, nil, "x"))
show(club.turned { from = { row = 1, seat = 2 }, open = false, size = 1.5 })
show(club.next(nil), club.next("Club"), club.next(club.Level.Master), club.half(9), club.half(nil))

local kim = club.Member { name = "Kim", level = "Club", seat = { row = 3, seat = 4 }, friends = { "Zoé", "Lou" }, points = { a = 1, b = 2 } }
local better = club.promote(kim)
show(better.name, better.level, better.rating, better.seat, list(better.friends), pairs_of(better.points))
show(pairs_of(club.ratings { kim, better }), pairs_of(club.levels { kim }), club.by_level { Club = { "a", "b" }, Master = {} })
show(list(club.endings(), club.told))
show(club.told(club.Ending.Match { club.Ending.Draw, club.Ending.After(club.Ending.Win("x"), nil) }), club.told { kind = "Win", value = "Lou" })
for _, ending in ipairs(club.endings()) do
  if ending.kind == "Draw" then print("a draw") elseif ending.kind == "Score" then show("score", ending.value1, ending.value2) end
end
show(list(club.endings()), club.endings()[2] == club.Ending.Win("Zoé"), club.endings()[4] == club.endings()[4], club.endings()[1] == club.Ending.Draw)
local folder = { name = "a", inside = {} }
show(club.deepest(folder) == club.Folder { name = "a/", inside = { folder, folder }, next = folder }, club.deepest(folder))

local games = club.games(2)
show(club.Game.is(games[1]), club.Timed.is(games[1]), club.Timed.is(games[2]), club.Named.is(games[1]), club.Game.is(club), games[2].seconds, games[2]:label())
show(list(club.labels { { game = games[2] }, { game = club.Game.blitz(5), note = "fast" } }))
show(club.busiest(nil, nil), club.busiest(games[1], nil).title)
games[1]:play()
games[1].moves = games[1].moves + 3
show(club.busiest(games[1], games[2]).moves, club.Game.limit(), club.Game.get_made())
show("found again", club.busiest(games[1], games[2]) == games[1], ({ [games[1]] = "yes" })[club.busiest(games[1], nil)], games[1] == games[2])
local clock = club.Timed.new("clock", 2.5)
show(clock.title, clock:play(2), club.label_of(clock), clock.hat, club.Game.play(clock, 3))
function club.Game:about() return self.title .. " by hand" end
show(clock:about(), games[1]:about())

show(club.each({ "a", "Zoé 🐸" }, function(name, place) show(name, place) return #name end))
show(list(club.chosen(games, function(game) return club.Timed.is(game) end), function(game) return game.title end))
show(club.changed(kim, function(member) member.rating = (member.rating or 0) + 1 return member end).rating)
show(club.played(function() return club.Game.new("new", 4) end), club.played(function() end))
show(club.each({ "a" }, setmetatable({}, { __call = function(_, name, place) return 7 end })))
local rung = {}
local bell = club.Bell.new(function(number) rung[#rung + 1] = number end)
bell:press()
coroutine.wrap(function() bell:press() end)()
bell:press()
bell:silence()
bell:press()
show(list(rung), bell.presses)
show(club.attempt(function() end), club.attempt(function() club.parse(""):nothing() end):match("^LuaError"), club.attempt(function() assert(club.parse("")) end))

local kept = setmetatable({}, { __mode = "k" })
do
  local ring = setmetatable({}, { __call = function() end })
  kept[ring] = true
  bell = club.Bell.new(ring)
end
collectgarbage() collectgarbage()
show("kept while the bell is", next(kept) ~= nil)
bell = nil
collectgarbage() collectgarbage()
show("gone with it", next(kept) == nil)
local names = {}
for k = 1, 100000 do names[k] = "x" end
show(club.each(names, function() return 1 end))

show((club.reversed("abc\0"):gsub("%z", "0")), #club.reversed(""), club.lambda(1, 2), club.parse("four"))
local none, why = club.parse("")
show(none, why.code, why.message, why)

refused("a move back", clock.play, clock, -1)
refused("an Int8 of 200", club.widths, 200, 0, 0, 0, 0, false)
refused("a UInt64 of -1", club.widths, 0, 0, 0, -1, 0, false)
refused("a text for a number", club.half, "9")
refused("half a number", club.half, 9.5)
refused("a number for a text", club.greeting, 3)
refused("a number for a truth", club.greeting, "a", 1, 1)
refused("half a letter", club.greeting, "\195")
refused("a level that is none", club.next, "Queen")
refused("a level that is a number", club.next, 2)
refused("a member for what has a label", club.label_of, kim)
refused("a file for a game", club.busiest, io.stdout, nil)
refused("one member for several", club.ratings, kim)
refused("a number among texts", club.each, { "a", 3 }, function() end)
refused("a text for a list", club.labels, "ab")
refused("a seat of 300", club.turned, { from = { row = 1, seat = 300 }, open = false, size = 1.5 })
refused("a member without friends", club.promote, { name = "Kim", level = "Club", points = {} })
refused("a member with a hat", club.Member, { name = "Kim", hat = 3 })
refused("an ending that is none", club.told, { kind = "Loss" })
refused("a list for a map", club.by_level, { "a" })
refused("a number for a function", club.each, { "a" }, 3)
refused("no function", club.each, { "a" })
refused("a function that gives a text", club.each, { "a" }, function(name) return name end)
refused("a function that gives a number in a member", club.changed, kim, function(member) member.friends[1] = 5 return member end)
refused("a function that fails", club.each, { "a" }, function() error("no, é", 0) end)
refused("a function that fails with a table", function()
  local mine = {}
  local _, wrong = pcall(club.each, { "a" }, function() error(mine) end)
  error(wrong == mine and "the very table" or "another", 0)
end)
refused("an error of the program's", club.each, { "a" }, function() error(club.Error.new("NO", "why not")) end)
refused("a function that waits", coroutine.wrap(function() club.each({ "a" }, function() coroutine.yield() end) end))
refused("a name that a game has not", function() clock.hat = 1 end)
refused("a title of its own", function() clock.title = "other" end)
refused("moves that are a text", function() clock.moves = "many" end)
refused("no game at all", club.Game.play, "clock", 1)
folder.inside[1] = folder
refused("a folder in itself", club.deepest, folder)
folder.inside[1] = nil
for _, name in ipairs { "__gc", "__index", "__tostring", "__newindex" } do
  pcall(getmetatable(clock)[name], "clock", "title", 3)
  pcall(getmetatable(clock)[name], io.stdout, "title", 3)
  pcall(getmetatable(clock)[name])
end

-- Closed by hand, which `local game <close> = ...` does in Lua 5.4 and later.
local short = club.Game.new("short")
getmetatable(short).__close(short)
refused("a game that was closed", short.play, short)
show(short)
if club.half(2) and _VERSION >= "Lua 5.4" then
  load([[local club = ...; do local game <close> = club.Game.new("in a block"); print(game:label()) end]])(club)
else
  print("game in a block")
end

local long = ("🐸"):rep(100000)
show(club.greeting(long) == "hello " .. long, #club.reversed(("\0"):rep(1000000)))
for turn = 1, 2 do
  for k = 1, 50000 do club.Game.new("g" .. k) end
  collectgarbage() collectgarbage()
end
show("100,000 games", collectgarbage("count") < 20000)

-- A call from a call from a call...
local function deeper(depth)
  return club.each({ "a" }, function() return depth == 0 and 0 or 1 + deeper(depth - 1) end)
end
show(deeper(40))
local went, wrong = pcall(deeper, 100000)
show("without end", went, tostring(wrong):match("overflow") or tostring(wrong))
show(club.half(2))
