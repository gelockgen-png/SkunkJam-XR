#if UNITY_EDITOR && UNITY_IOS
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using System.IO;
public static class SkunkJamGamePostprocess {
    [PostProcessBuild(999)]
    public static void AddInput(BuildTarget target,string path) {
        if(target!=BuildTarget.iOS)return;
        string file=PBXProject.GetPBXProjectPath(path);var p=new PBXProject();p.ReadFromFile(file);
        p.AddFrameworkToProject(p.GetUnityFrameworkTargetGuid(),"CoreBluetooth.framework",false);
        p.AddFrameworkToProject(p.GetUnityFrameworkTargetGuid(),"QuartzCore.framework",false);
        p.AddBuildProperty(p.GetUnityFrameworkTargetGuid(),"OTHER_LDFLAGS","-ObjC");
        p.AddFrameworkToProject(p.GetUnityFrameworkTargetGuid(),"ARKit.framework",false);
        p.AddFrameworkToProject(p.GetUnityFrameworkTargetGuid(),"CoreVideo.framework",false);
        p.WriteToFile(file);
        var plist=new PlistDocument();string info=Path.Combine(path,"Info.plist");plist.ReadFromFile(info);
        plist.root.SetString("NSBluetoothAlwaysUsageDescription","Connect to the SkunkJam game controller.");
        plist.WriteToFile(info);
    }
}
#endif
