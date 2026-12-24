package.cpath = "out/lua/?.so;" .. package.cpath
local twice = require "twice"
local box, tall = twice.Box.new(1), twice.Tall.new(2)
box.value = 5
print("Lua", twice.max_height(), twice.max_height2(), twice.usage(1, 2), twice.server().port_number, twice.server().port_number2)
print("Lua", box.value, box:set_value(4), box.value, box:get_value(), box:max_height(), tall:max_height(), tall:max_height2())
-- A Float32 out of range is refused, and an infinity is one.
for _, call in ipairs { function() return twice.small(1e300) end, function() return twice.smalls { 1, 1e300 } end, function() return twice.small(1 / 0) end } do
    local ok, said = pcall(call)
    print("Lua", ok, ok and said or said:match("1e%+300 is too large for a Float32"))
end
print("Lua", twice.mixed({ red = 1, blue = 2 }).red, twice.IOBox.new():size(), twice.larger(twice.IoBox2.new()):twice())
