require 'xcodeproj'
require 'fileutils'
path = ENV.fetch('XCODE_PROJECT')
root = File.dirname(path)
source = File.join(ENV.fetch('GITHUB_WORKSPACE'), 'Assets/Plugins/iOS/libSkunkJamAprilTag.a')
abort 'Missing native AprilTag archive' unless File.file?(source)
relative = 'Libraries/SkunkJamAprilTag/libSkunkJamAprilTag.a'
destination = File.join(root, relative)
FileUtils.mkdir_p(File.dirname(destination))
FileUtils.cp(source, destination)
project = Xcodeproj::Project.open(path)
target = project.targets.find { |t| t.name == 'UnityFramework' }
abort 'UnityFramework target not found' unless target
existing = target.frameworks_build_phase.files_references.compact.find { |f| File.basename(f.path.to_s) == 'libSkunkJamAprilTag.a' }
unless existing
  ref = project.main_group.new_file(relative)
  target.frameworks_build_phase.add_file_reference(ref, true)
end
project.save
puts 'AprilTag static library linked into UnityFramework'
