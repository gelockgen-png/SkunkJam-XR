# SkunkJam Tag Lab — standalone iPhone optical test

This small native iOS app is separate from Unity and does not require a Unity license, a local Unity export, GitHub CLI, or a release ZIP. The existing XR game remains unchanged. It tests the detached printed marker, not gameplay or IMU integration.

On GitHub Actions select **Build AprilTag iPhone Test**, choose **xr-apriltag-diagnostics**, and Run workflow if no push build is already running. Download **SkunkJam-TagLab-iPhone** from a successful run, extract the IPA, and install it with Sideloadly. Allow camera access. The app uses the rear wide camera, landscape phone orientation, tag36h11 ID 0 with 48 mm black-border width. The cube is an overlay on the exact analyzed grayscale frame. Camera-relative pose, scan rate, detector time and result age are shown; result age is not total latency. Approximate focal data is labeled when calibrated intrinsics are absent. A synthetic official-tag/blank-frame smoke test runs before iOS compilation.

Test a stationary detached marker at measured distances, then move and rotate it. Keep its outer corners and border unobstructed. Verify that pose disappears when the tag is hidden. This app does not yet implement headset/world-space pose, stereo view, ESP32, IMU fusion, or game controls. Physical accuracy and actual IPA installation require device testing.
