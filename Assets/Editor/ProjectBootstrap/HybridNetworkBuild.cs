using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
using System.IO;
using UnityEditor.Callbacks;
#endif

namespace ProjectBootstrap
{
    // Local lab streams opt-in images to a private IPv4 address, not to a public service.
    sealed class HybridNetworkBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder => 10;
        static InsecureHttpOption previous;
        public void OnPreprocessBuild(BuildReport report)
        {
            previous = PlayerSettings.insecureHttpOption;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        }
        public void OnPostprocessBuild(BuildReport report)
        {
            PlayerSettings.insecureHttpOption = previous;
        }
#if UNITY_IOS
        [PostProcessBuild(20)]
        static void LocalNetwork(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            var plist = new PlistDocument();
            var file = Path.Combine(path, "Info.plist");
            plist.ReadFromFile(file);
            plist.root.SetString("NSLocalNetworkUsageDescription", "Connect to your own SkunkJam tracking laptop and controller on the local network.");
            var ats = plist.root.values.ContainsKey("NSAppTransportSecurity")
                ? plist.root["NSAppTransportSecurity"].AsDict()
                : plist.root.CreateDict("NSAppTransportSecurity");
            ats.SetBoolean("NSAllowsLocalNetworking", true);
            plist.WriteToFile(file);
        }
#endif
    }
}
