package.cpath = "out/lua/?.so;" .. package.cpath
local more, club = require "more", require "club"
local refused, went, wrong = 0, 0, 0
for turn = 1, 2000 do
  -- Kept by the library, and called by whichever state tells: that is an error unless it is this one.
  more.listen(function(text) return turn > 0 and #text or 0 end)
  local is_told, why = pcall(more.tell, "abc")
  if is_told then
    went = went + 1
  elseif why.code == "FLET3108" then
    refused = refused + 1
  else
    wrong = wrong + 1
  end
  if turn % 3 == 0 then more.deafen() end
  local game = club.Game.new("g" .. turn, turn)
  if game:play() ~= turn + 1 or game.title ~= "g" .. turn then wrong = wrong + 1 end
  if club.each({ "a", "b" }, function(name, place) return club.half(turn) + place end) ~= turn // 2 * 2 + 1 then wrong = wrong + 1 end
end
return (went > 0 and "some went" or "none went") .. ", " .. (refused > 0 and "some were refused" or "none was refused") .. ", wrong: " .. wrong
