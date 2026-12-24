$LOAD_PATH.unshift(*Dir["#{__dir__}/out/ruby/*/lib"])
require "twice"
box, tall = Twice::Box.new(1), Twice::Tall.new(2)
box.value = 5
puts "Ruby #{Twice.max_height} #{Twice.max_height2} #{Twice.usage(1, 2)} #{Twice.server.port_number}#{Twice.server.port_number2} " \
  "#{box.value} #{box.set_value(4)} #{box.value} #{box.get_value} #{box.max_height} #{tall.max_height} #{tall.max_height2} #{(0..2).map { |k| Twice.level(k) }}"
# A Float32 out of range is refused, and an infinity is one.
[-> { Twice.small(1e300) }, -> { Twice.smalls([1.0, 1e300]) }, -> { Twice.small(Float::INFINITY) }].each do |call|
  puts "Ruby #{call.call}"
rescue RangeError => e
  puts "Ruby #{e.class}: #{e.message}"
end
puts "Ruby #{Twice.mixed(Twice::RgbColor2.new(red: 1, blue: 2)).red} #{Twice::IOBox.new.size} #{Twice.larger(Twice::IoBox2.new).twice}"
