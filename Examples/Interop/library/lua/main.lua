-- frog build --lib --for lua scoring.flet && lua lua/main.lua
package.cpath = "build/lua/?.so;" .. package.cpath
local scoring = require "scoring"

local kim, lou = scoring.Card.new("Kim"), scoring.Card.new("Lou")
print(kim:add({ distance = 120, height = 30, clean = true }) .. " points for " .. kim.player .. " " .. kim:medal())
lou:add({ distance = 80, height = 5, clean = false })
print("the best first: " .. table.concat(scoring.podium({ lou, kim }), ", "))
local went, foul = pcall(lou.add, lou, { distance = -5, height = 0, clean = false })
if not went then
  print(foul.code .. ": " .. foul.message)
end
