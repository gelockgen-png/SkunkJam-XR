using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
namespace ProjectBootstrap
{
    // The native archive is generated on a Mac before Unity opens the project.
    sealed class TagNativeImport : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;
        public void OnPreprocessBuild(BuildReport report)
        {
            if(report.summary.platform!=BuildTarget.iOS)return;
            const string path="Assets/Plugins/iOS/libSkunkJamAprilTag.a";
            var plugin=AssetImporter.GetAtPath(path) as PluginImporter;
            if(plugin==null)throw new BuildFailedException("Run bash Tools/apriltag/build_ios.sh before the iOS build.");
            plugin.SetCompatibleWithAnyPlatform(false);
            plugin.SetCompatibleWithEditor(false);
            plugin.SetCompatibleWithPlatform(BuildTarget.iOS,true);
            plugin.SaveAndReimport();
        }
    }
}
