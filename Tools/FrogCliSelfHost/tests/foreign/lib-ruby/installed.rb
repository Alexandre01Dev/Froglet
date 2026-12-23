# The package as a gem: built, installed in a folder of its own, and found there. ARGV: the folder of the package.
require "rubygems/package"
require "rubygems/installer"
require "tmpdir"

Dir.mktmpdir do |home|
  # As `gem install` finds it, and Fiddle with it.
  Gem.use_paths(home, [home, *Gem.path])
  spec = Dir.chdir(ARGV[0]) { Gem::Specification.load("club.gemspec") }
  abort "this Ruby would not take it" unless Gem::Platform.respond_to?(:match_spec?) ? Gem::Platform.match_spec?(spec) : Gem::Platform.match(spec.platform)
  file = Dir.chdir(ARGV[0]) { File.expand_path(Gem::DefaultUserInteraction.use_ui(Gem::SilentUI.new) { Gem::Package.build(spec) }) }
  Gem::Installer.at(file, install_dir: home, document: []).install
  File.delete(file)
  Gem::Specification.reset
  gem "club"
  require "club"
  puts "installed: #{Club.half(9)} #{Gem.loaded_specs["club"].full_name.sub(/-[^-]+-[^-]+\z/, "-<this machine>")} #{$LOADED_FEATURES.any? { |path| path.start_with?(File.realpath(home)) }}"
end
