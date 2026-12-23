# What club.flet has not: whole numbers of 64 bits, overloads, what the library keeps, workers, names, and a library that cannot start.
$LOAD_PATH.unshift(*Dir["#{__dir__}/out/ruby/*/lib"])
require "more"
require "names"
require "pixels"
require "unlucky"
require "string_library"
Encoding.default_external = Encoding::UTF_8

def refused(what)
  puts "#{what}: #{yield.inspect}, which should have been refused"
rescue StandardError => wrong
  puts "#{what}: #{wrong.class}: #{wrong.message}"
end

puts [More.same(-2**63), More.same(2**63 - 1), More.exact(2**62 + 1), More.greatest].inspect
refused("2^63") { More.same(2**63) }
refused("3.0 for a whole number") { More.same(3.0) }
puts More.mixed(2).map { |holder| [holder.box.size, holder.number] }.inspect
puts More.names([1, 2**60]).inspect.gsub(" => ", "=>"), More.widest([More::Interval.new(1, 3), More::Interval.new(from: -2**63, to: -2**63 + 5)]).to
puts [More.echo("a\0b"), More.echo("🐸\0"), More.echo(""), More.echo("caf\xE9".dup.force_encoding("ISO-8859-1"))].inspect, More.small(0.1)

puts [More::Box.new(3).size, More::Box.new_box(More::Box.new(4)).size, More::Box.new_string_int("four", 2).size].inspect
puts [More::Box.new(3).with_int(2).size, More::Crate.new(3).with_box(More::Box.new(2)).size, More::Crate.new(3).with("crate")].inspect
puts [More::Box.of_list_int([1, 2]).size, More::Box.of_fun_int { 7 }.size].inspect
puts [More.show_int(1), More.show_string_int("a", 3), More.show_shape(More::Shape::Bar.new(1.0, 2)), More.show_map_string_int({ "a" => 1 }), More.show_fun_int { 1 }].inspect
puts [More.sum_pair(More::Pair.new(1, 2)), More.turn_side(:left), More::Odd.new.dispose, More::Odd.prototype, More.require(1, 2), More.delete(3)].inspect

heard = []
More.listen(->(text) { heard << text; text.length })
More.listen(->(text) { More.tell("deeper") if text == "deep"; 1 })
puts Thread.new { More.tell("from a thread") }.value, More.tell("deep"), heard.inspect
More.deafen
puts More.tell("nobody")
3.times { |k| More.store(More::Box.new(k)) }
GC.start
puts More.stored_sizes.inspect, More.stored_boxes.map(&:size).inspect

path = Names::Path.new(type: "a", self: 1, class_: 2)
puts [path.type, path.self, path.class_, path.class].inspect
puts [Names.call(1, 2, 3), Names.name("Zoé", :some), Names.self(Names::Reader.new, true, 0.5), Names.each(->(n, text) { n }, Names::Text.new([1], path), Names::Value.new(5, true))].inspect
puts Names::Box.new(Names::Object.new).to_s, "#{Names::Box.new(Names::Object.new)}", Names::Object.make(3), Names::Object.new.object
puts Names.go(Names::Action::Go.new(:default)).inspect, Names.options(Names::Option.new(1, [])).length
kept = Names::Object.new
puts Names.keep(-> { nil }, kept) == kept, Names.keep(-> { Names::Object.new }, kept) == kept

puts Pixels.squares(1000), Pixels.halves([2, 4]).inspect, Pixels.told([1, 2, 3]) { |n| n > 1 }
refused("a half on another core") { Pixels.halves([1]) }
counter = Pixels::Counter.new
puts Array.new(4) { Thread.new { counter.add([1, 2]) } }.map(&:value).max

3.times { refused("a library that cannot start") { Unlucky.luck } }
puts "Ruby's own name: #{StringLibrary.twice(4)}"
