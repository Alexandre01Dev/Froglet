# Every kind of value of club.flet, from Ruby: what goes and comes, what is refused, what is let go of.
$LOAD_PATH.unshift(*Dir["#{__dir__}/out/ruby/*/lib"])
require "club"
require "timeout"
require "weakref"
Encoding.default_external = Encoding::UTF_8
include Club

def refused(what)
  puts "#{what}: #{yield.inspect}, which should have been refused"
rescue StandardError, NoMethodError => wrong
  puts "#{what}: #{wrong.class}: #{wrong.message.sub(/0x\h+/, "...")}"
end

puts [Club.area_float(3), Club.area_float_float(2, 5), Club.widths(-1, 2, 3, 2**63 - 1, 0.5, true)].inspect
puts [Club.greeting, Club.greeting("Zoé 🐸", 2, true, "ça va"), Club.greeting("you", 1, false, "x")].join(" | ")
puts Club.turned(Table.new(Spot.new(1, 2), false, 1.5)).inspect
puts [Club.next(nil), Club.next(:club), Club.next(Level::MASTER), Club.half(9), Club.half(nil)].inspect

kim = Member.new(name: "Kim", level: :club, seat: Spot.new(row: 3, seat: 4), friends: %w[Zoé Lou], points: { "a" => 1, "b" => 2 })
puts Club.promote(kim).inspect.gsub(" => ", "=>")
puts Club.ratings([kim, Club.promote(kim)]).inspect.gsub(" => ", "=>"), Club.levels([kim].each).to_a.inspect, Club.by_level(club: %w[a b], master: [])
puts Club.endings.map { |ending| Club.told(ending) }.inspect
puts Club.told(Ending::Match.new([Ending::Draw, Ending::After.new(Ending::Win.new("x"), nil)]))
Club.endings.each do |ending|
  case ending
  when Ending::Draw then puts "a draw"
  when Ending::Score then puts "score #{ending.value1} #{ending.value2}"
  end
end
puts Club.endings.last.inspect, Club.endings[1].with(value: "Lou") == Ending::Win.new("Lou"), Club.endings[1].to_h == { value: "Zoé" }
puts Club.deepest(Folder.new("a", [], nil)) == Folder.new("a/", [Folder.new("a", [], nil)] * 2, Folder.new("a", [], nil))
puts({ Spot.new(1, 2) => "found" }[Spot.new(1, 2)], Spot.new(1, 2).frozen?)

games = Club.games(2)
puts games.map(&:class).inspect, games[1].seconds, games[1].label
puts Club.labels([Entry.new(games[1], nil), Entry.new(Game.blitz(5), "fast")]).inspect
puts Club.busiest(nil, nil).inspect, Club.busiest(games[0], nil).title
games[0].play
games[0].moves += 3
puts Club.busiest(games[0], games[1]).moves, Game.limit, Game.made
puts "found again: #{Club.busiest(games[0], games[1]) == games[0]} #{games.index(Club.busiest(games[0], nil))} #{{ games[0] => 1 }[Club.busiest(games[0], nil)]} #{games[0] == games[1]}"
clock = Timed.new("clock", 2.5)
puts [clock.title, clock.play(2), Club.label_of(clock), clock.is_a?(Game), clock.is_a?(Named), clock].inspect

# A class of the program's own.
class Blindfold < Game
  def initialize(title)
    super(title, 7)
    @seen = false
  end

  def about
    "#{title} #{moves} #{@seen}"
  end
end
puts Blindfold.new("dark").about, Club.label_of(Blindfold.new("dark"))

puts Club.each(["a", "Zoé 🐸"]) { |name, place| puts "#{name.inspect} #{place}"; name.length }
def measure(name, place)
  name.length + place
end
puts Club.each(%w[a b], ->(name, place) { place }), Club.each(%w[a b], method(:measure))
puts Club.chosen(games) { |game| game.is_a?(Timed) }.map(&:title).inspect
puts Club.changed(kim) { |member| member.with(rating: (member.rating || 0) + 1) }.rating
puts Club.played { Game.new("new", 4) }, Club.played { nil }
puts [Club.attempt {}, Club.attempt { 1 / 0 }, Club.attempt { Club.parse("") }].join(" | ")
rung = []
bell = Bell.new { |number| rung << number }
bell.press
Thread.new { bell.press }.join
bell.press
bell.silence
bell.press
puts rung.inspect
puts Club.each(["x"] * 20_000) { 1 }

puts [Club.reversed("abc\0"), Club.reversed(""), Club.reversed([1, 255]), Club.lambda(1, 2), Club.parse("four")].inspect

refused("no number") { Club.parse("") }
refused("a move back") { clock.play(-1) }
refused("an Int8 of 200") { Club.widths(200, 0, 0, 0, 0, false) }
refused("a UInt64 above the greatest Int") { Club.widths(0, 0, 0, 2**63, 0, false) }
refused("a UInt64 of -1") { Club.widths(0, 0, 0, -1, 0, false) }
refused("a text for a number") { Club.half("9") }
refused("a number for a text") { Club.greeting(3) }
refused("a number for a truth") { Club.greeting("a", 1, 1) }
refused("half a letter") { Club.greeting("\xC3") }
refused("a level that is none") { Club.next(:queen) }
refused("a member for what has a label") { Club.label_of(kim) }
refused("a class of the program's that says it has a label") { Club.label_of(Class.new { include Named }.new) }
refused("one member for several") { Club.ratings(kim) }
refused("a text for a list") { Club.labels("ab") }
refused("a seat of 300") { Club.turned(Table.new(Spot.new(1, 300), false, 1.5)) }
refused("a seat of 300 in a member") { Club.promote(kim.with(seat: Spot.new(3, 300))) }
refused("a member without friends") { Member.new(name: "Kim", level: :club, points: {}) }
refused("a member with a hat") { Member.new(name: "Kim", hat: 3) }
refused("a spot of three") { Spot.new(1, 2, 3) }
refused("an ending that is none") { Club.told(3) }
refused("a list for a map") { Club.by_level([1]) }
refused("a number for a function") { Club.each(["a"], 3) }
refused("no function") { Club.each(["a"]) }
refused("a function that gives a text") { Club.each(["a"]) { |name| name } }
refused("a function that fails") { Club.each(["a"]) { {}.fetch(:hat) } }
refused("a function of one parameter") { Club.each(["a"], ->(name) { name.length }) }
refused("a function left by a break") { Club.each(["a"]) { break } }
refused("a function left by a throw") { catch(:out) { Club.each(["a"]) { throw :out } } }
refused("a copy of a game") { clock.dup }
refused("a game written down") { Marshal.dump(clock) }
refused("a game that was let go of") { Game.new("gone").tap(&:release!).play }
refused("an error of the program's") { Club.each(["a"]) { raise Club::Error.new("NO", "why not") } }
begin
  Club.parse("")
rescue Club::Error => wrong
  puts "its code: #{wrong.code}"
end
# Before Ruby 3.4, a Timeout is a throw.
begin
  Timeout.timeout(0.2) { Club.each(["a"]) { sleep 20; 1 } }
rescue Timeout::Error, LocalJumpError
  puts "a function that takes too long is stopped, and the library goes on: #{Club.half(8)}"
end
[-> { Thread.current.kill }, -> { sleep }].each do |what|
  stopped = Thread.new { Club.each(["a"]) { what.call; 1 }; puts "a thread that was stopped goes on" }
  sleep 0.1 while stopped.status == "run"
  stopped.kill
  begin
    stopped.join
  rescue Exception => wrong
    puts "a thread that was stopped: #{wrong.message}, and the library goes on: #{Club.half(8)}"
  end
end
# While a fiber waits inside a function given to the library, no other of its thread may call it.
fiber = Fiber.new { Club.each(%w[a b]) { |name, place| Fiber.yield(name) + Club.half(4) + place } }
first = fiber.resume
refused("a call around a fiber") { Club.half(2) }
puts [first, Thread.new { fiber.alive? }.value, fiber.resume(10), fiber.resume(20), Club.half(2)].inspect
long = "🐸" * 100_000
puts Club.greeting(long) == "hello #{long}", Club.reversed("\0" * 1_000_000).length

# What is let go of: 100,000 objects, and what a bell keeps.
rings = Array.new(200) { |k| ring = Object.new; ring.define_singleton_method(:call) { |_| k }; Bell.new(ring); WeakRef.new(ring) }
20_000.times { |k| Game.new("g#{k}") }
memory = -> { `ps -o rss= -p #{$$}`.to_i / 1024 }
GC.start
Club.half(1)
GC.start
puts "rings that are left: #{rings.count(&:weakref_alive?) < 20}"
before = memory.call
100_000.times { |k| Game.new("another game of a series that is long, number #{k}") }
GC.start
puts "memory: #{memory.call - before < 60 ? "as before" : "#{before} then #{memory.call} MB"}"

wrong = Queue.new
Array.new(8) do |number|
  Thread.new do
    200.times do |turn|
      game = Game.new("g#{number}", turn)
      wrong << "a game" if game.play != turn + 1 || game.title != "g#{number}"
      # A function that calls the library, while the others wait for it.
      wrong << "a function" if Club.each(%w[a b]) { |_, place| Club.half(turn) + place } != turn / 2 * 2 + 1
      begin
        game.play(-1)
      rescue Club::Error => error
        wrong << error.code if error.code != "NO_WAY_BACK"
      end
    end
  end
end.each(&:join)
puts "8 threads: #{wrong.size} wrong answers"
if Process.respond_to?(:fork)
  $stdout.flush
  child = fork { puts "in a child: #{Club.half(8)} #{games[0].label}"; $stdout.flush; exit!(true) }
  Process.wait(child)
end
