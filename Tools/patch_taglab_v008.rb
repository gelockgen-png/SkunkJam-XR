require 'xcodeproj'
require 'fileutils'
p=ENV.fetch('XCODE_PROJECT')
root=File.dirname(p)
workspace=ENV.fetch('GITHUB_WORKSPACE')
project=Xcodeproj::Project.open(p)
target=project.targets.find{|t|t.name=='Unity-iPhone'}
abort 'Unity-iPhone target missing' unless target
dir='SkunkJamTagLab'
FileUtils.mkdir_p(File.join(root,dir))
{
 'SkunkJamTagLab.m'=>'Assets/Plugins/iOS/SkunkJamTagLab.m',
 'SkunkJamInputLab.m'=>'Assets/Plugins/iOS/SkunkJamInputLab.m',
 'SkunkJamArena.mm'=>'Assets/Plugins/iOS/SkunkJamArena.mm',
 'ArenaMotion.h'=>'Tools/ArenaMotion.h',
 'RookLOD.b64'=>'Assets/Plugins/iOS/RookLOD.b64',
 'libSkunkJamAprilTag.a'=>'Assets/Plugins/iOS/libSkunkJamAprilTag.a',
 'AprilTag-LICENSE.txt'=>'Assets/Plugins/iOS/AprilTag-LICENSE.txt'
}.each{|name,src|FileUtils.cp(File.join(workspace,src),File.join(root,dir,name))}
source=project.main_group.new_file("#{dir}/SkunkJamTagLab.m")
target.add_file_references([source])
bf=target.source_build_phase.files.find{|f|f.file_ref==source}
abort 'Source not attached' unless bf
bf.settings={'COMPILER_FLAGS'=>'-fobjc-arc'}
input=project.main_group.new_file("#{dir}/SkunkJamInputLab.m")
target.add_file_references([input])
input_build=target.source_build_phase.files.find{|f|f.file_ref==input}
abort 'Input Lab source not attached' unless input_build
input_build.settings={'COMPILER_FLAGS'=>'-fobjc-arc'}
arena=project.main_group.new_file("#{dir}/SkunkJamArena.mm")
target.add_file_references([arena])
arena_build=target.source_build_phase.files.find{|f|f.file_ref==arena}
abort 'Arena source not attached' unless arena_build
arena_build.settings={'COMPILER_FLAGS'=>'-fobjc-arc -std=c++17'}
rook=project.main_group.new_file("#{dir}/RookLOD.b64")
target.resources_build_phase.add_file_reference(rook,true)
lib=project.main_group.new_file("#{dir}/libSkunkJamAprilTag.a")
target.frameworks_build_phase.add_file_reference(lib,true)
license=project.main_group.new_file("#{dir}/AprilTag-LICENSE.txt")
target.resources_build_phase.add_file_reference(license,true)
%w[ARKit CoreVideo CoreMedia CoreGraphics QuartzCore CoreBluetooth SceneKit].each{|name|target.add_system_framework(name)}
target.build_configurations.each do |cfg|
  cfg.build_settings['CLANG_ENABLE_MODULES']='YES'
  flags=cfg.build_settings['OTHER_LDFLAGS'];flags=flags.nil? ? ['$(inherited)'] : (flags.is_a?(Array) ? flags.dup : [flags]);flags << '-lz';cfg.build_settings['OTHER_LDFLAGS']=flags.uniq
  paths = cfg.build_settings['LIBRARY_SEARCH_PATHS']
  paths = paths.nil? ? ['$(inherited)'] : (paths.is_a?(Array) ? paths.dup : [paths])
  paths << '$(PROJECT_DIR)/SkunkJamTagLab'
  cfg.build_settings['LIBRARY_SEARCH_PATHS'] = paths.uniq
  puts "#{cfg.name} library search paths: #{paths.join(' ')}"
end
abort 'AprilTag archive missing from export' unless File.file?(File.join(root,dir,'libSkunkJamAprilTag.a'))
project.save
puts 'Added optical lab to original Unity application target'
