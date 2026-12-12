# Windows export and cloud packaging (no GitHub CLI or cloud Unity license)

1. Download the ZIP of this branch from https://github.com/gelockgen-png/SkunkJam-XR/archive/refs/heads/xr-apriltag-diagnostics.zip and extract it.
2. Open the project in Unity Hub using Unity 6000.6.0f1 with iOS Build Support and an activated local license. Close the editor before exporting with the existing StereoBuilder.BuildIos batch method.
3. Export Builds/iOS and zip the entire exported Xcode project as SkunkJam-iOS.zip.
4. In the repository's browser Releases page create a new release tag (e.g. apriltag-ios-v1) and attach that ZIP. Do not reuse an old Unity export.
5. In Actions > Package local iOS export > Run workflow choose xr-apriltag-diagnostics and enter the new release tag. The runner builds the pinned native AprilTag library and adds it to the exported UnityFramework target before compiling the unsigned IPA.
6. Download the SkunkJam-iPhone artifact and install using Sideloadly.

The existing cloud-license workflow is unchanged. This route requires a local Unity activation but no UNITY_LICENSE repository secret. The workflow explicitly rejects older exports without the new detector symbol. Native compilation, Xcode linking and on-device behavior are not yet verified.
