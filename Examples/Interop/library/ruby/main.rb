# frog build --lib --for ruby scoring.flet && ruby ruby/main.rb
# With Bundler, `bundle add scoring --path build/ruby/scoring` takes the place of the next line.
$LOAD_PATH.unshift File.expand_path("../build/ruby/scoring/lib", __dir__)
require "scoring"

kim = Scoring::Card.new("Kim")
lou = Scoring::Card.new("Lou")
points = kim.add(Scoring::Jump.new(distance: 120, height: 30, clean: true))
puts "#{points} points for #{kim.player} #{kim.medal}"
lou.add(Scoring::Jump.new(distance: 80, height: 5, clean: false))
puts "the best first: #{Scoring.podium([lou, kim]).join(", ")}"
begin
  lou.add(Scoring::Jump.new(distance: -5, height: 0, clean: false))
rescue Scoring::Error => foul
  puts "#{foul.code}: #{foul.message}"
end
