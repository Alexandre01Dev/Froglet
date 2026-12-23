-- What is beside the module: the types for the editors are Lua, and the rockspec says where the module goes.
local folder = arg[1]
local club = assert(loadfile(folder .. "/library/club.lua"))()
print(type(club.Game.new), type(club.area_float), club.Level.Master)
local rock = {}
local read = assert(loadfile(folder .. "/club-0.1.0-1.rockspec", "t", rock))
if setfenv then setfenv(read, rock) end
read()
print(rock.package, rock.version, rock.build.install.lib.club, io.open(folder .. "/" .. rock.build.install.lib.club) ~= nil)
