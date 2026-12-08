#import <Foundation/Foundation.h>
#import <ARKit/ARKit.h>
#import <AVFoundation/AVFoundation.h>

extern "C" int SkunkJamLensKind(void *handle) {
    if (!handle) return 0;
    if (@available(iOS 16.0, *)) {
        ARVideoFormat *format = (__bridge ARVideoFormat *)handle;
        NSString *kind = format.captureDeviceType;
        if ([kind isEqualToString:AVCaptureDeviceTypeBuiltInUltraWideCamera]) return 2;
        if ([kind isEqualToString:AVCaptureDeviceTypeBuiltInWideAngleCamera]) return 1;
    }
    return 0;
}
extern "C" int SkunkJamDepthCapabilities() {
    int result = 0;
    if (@available(iOS 14.0, *)) {
        if ([ARWorldTrackingConfiguration supportsFrameSemantics:ARFrameSemanticSceneDepth]) result |= 1;
    }
    if (@available(iOS 13.0, *)) {
        if ([ARWorldTrackingConfiguration supportsFrameSemantics:ARFrameSemanticPersonSegmentationWithDepth]) result |= 2;
    }
    return result;
}
