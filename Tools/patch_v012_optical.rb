require 'xcodeproj'
require 'fileutils'
project_path=ENV.fetch('XCODE_PROJECT')
root=File.dirname(project_path)
workspace=ENV.fetch('GITHUB_WORKSPACE')
project=Xcodeproj::Project.open(project_path)
target=project.targets.find{|t|t.name=='UnityFramework'}
abort 'UnityFramework target missing' unless target
dir='SkunkJamOptical'
FileUtils.mkdir_p(File.join(root,dir))
FileUtils.cp(File.join(workspace,'Assets/Plugins/iOS/libSkunkJamAprilTag.a'),File.join(root,dir,'libSkunkJamAprilTag.a'))
lib=project.main_group.new_file("#{dir}/libSkunkJamAprilTag.a")
target.frameworks_build_phase.add_file_reference(lib,true)
source=target.source_build_phase.files.find{|bf|bf.file_ref && bf.file_ref.path.to_s.end_with?('SkunkJamTagLab.m')}
abort 'Missing exported Unity optical plugin source' unless source
source.settings ||= {}
source.settings['COMPILER_FLAGS']=[source.settings['COMPILER_FLAGS'],'-fobjc-arc'].compact.join(' ')

%w[ARKit CoreVideo CoreMedia QuartzCore CoreBluetooth].each{|name|target.add_system_framework(name)}
target.build_configurations.each do |cfg|
 paths=cfg.build_settings['LIBRARY_SEARCH_PATHS']
 paths=paths.nil? ? ['$(inherited)'] : (paths.is_a?(Array) ? paths.dup : [paths])
 cfg.build_settings['LIBRARY_SEARCH_PATHS']=(paths+['$(PROJECT_DIR)/SkunkJamOptical']).uniq
end
project.save
puts 'V012 optical detector linked into UnityFramework'
