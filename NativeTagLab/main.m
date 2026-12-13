#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#import <ARKit/ARKit.h>
#import <CoreImage/CoreImage.h>
#import <QuartzCore/QuartzCore.h>
#import <simd/simd.h>
#include <math.h>

typedef NS_ENUM(NSInteger, LabPhase) { Idle, Baseline, Concurrent, Recovery, NativeUltra, Finished };
static double Now(void){return CACurrentMediaTime();}
static NSString *TrackingName(ARCamera *c){
    if(!c)return @"NO FRAME";
    switch(c.trackingState){
        case ARTrackingStateNormal:return @"NORMAL";
        case ARTrackingStateNotAvailable:return @"UNAVAILABLE";
        case ARTrackingStateLimited:
            switch(c.trackingStateReason){
                case ARTrackingStateReasonInitializing:return @"LIMITED: initializing";
                case ARTrackingStateReasonExcessiveMotion:return @"LIMITED: motion";
                case ARTrackingStateReasonInsufficientFeatures:return @"LIMITED: room features";
                case ARTrackingStateReasonRelocalizing:return @"LIMITED: relocalizing";
                default:return @"LIMITED";
            }
    }
    return @"UNKNOWN";
}
@interface CameraLab : UIViewController <ARSessionDelegate,AVCaptureVideoDataOutputSampleBufferDelegate>
@end
@implementation CameraLab {
    ARSession *_ar;
    ARVideoFormat *_wideFormat,*_ultraFormat;
    AVCaptureSession *_aux;
    AVCaptureVideoDataOutput *_auxOutput;
    dispatch_queue_t _cameraQueue;
    CIContext *_ci;
    UIImageView *_arImage,*_auxImage;
    UILabel *_headline,*_stage,*_arInfo,*_auxInfo,*_summary,*_details;
    UIButton *_start,*_copy;
    NSTimer *_timer;
    NSMutableArray<NSString *> *_events,*_results,*_formats;
    LabPhase _phase;
    BOOL _baselineWide,_dualMotionMissing; BOOL _running,_arInterrupted,_auxInterrupted,_auxFailed,_baselinePass,_dualPass,_recoveryPass,_nativePass,_dualEvaluated,_nativeEvaluated,_aborted;
    double _phaseAt,_arLast,_auxLast,_arTimestamp,_auxTimestamp,_arPreviewAt,_auxPreviewAt,_sampleAt;
    NSUInteger _arCount,_auxCount,_prevAR,_prevAux,_samples,_good,_streak,_best,_arFrames,_auxFrames,_arInterruptions,_auxInterruptions;
    double _arHz,_auxHz,_sampleSeconds,_minAR,_minAux,_arFov,_auxFov;
    simd_float3 _firstPosition;
    BOOL _hasPosition;
    float _movement;
    NSString *_tracking,*_auxDescription,*_report;
    NSUInteger _generation;
}
- (UILabel *)label:(CGFloat)size color:(UIColor *)color {
    UILabel *l=[UILabel new];l.numberOfLines=0;l.textColor=color;
    l.font=[UIFont monospacedSystemFontOfSize:size weight:UIFontWeightMedium];return l;
}
- (UIButton *)button:(NSString *)title action:(SEL)sel {
    UIButton *b=[UIButton buttonWithType:UIButtonTypeSystem];[b setTitle:title forState:UIControlStateNormal];b.titleLabel.font=[UIFont systemFontOfSize:15 weight:UIFontWeightSemibold];b.tintColor=UIColor.whiteColor;b.backgroundColor=[UIColor colorWithRed:.13 green:.21 blue:.28 alpha:1];b.layer.cornerRadius=10;[b.heightAnchor constraintEqualToConstant:42].active=YES;[b addTarget:self action:sel forControlEvents:UIControlEventTouchUpInside];return b;
}
- (UIStackView *)stack:(NSArray<UIView *> *)items vertical:(BOOL)v spacing:(CGFloat)s {
    UIStackView *a=[[UIStackView alloc]initWithArrangedSubviews:items];a.axis=v?UILayoutConstraintAxisVertical:UILayoutConstraintAxisHorizontal;a.spacing=s;return a;
}
- (UIImageView *)preview {
    UIImageView *i=[UIImageView new];i.contentMode=UIViewContentModeScaleAspectFit;i.backgroundColor=UIColor.blackColor;i.layer.cornerRadius=10;i.clipsToBounds=YES;[i.heightAnchor constraintGreaterThanOrEqualToConstant:95].active=YES;return i;
}
- (void)viewDidLoad {
    [super viewDidLoad];
    self.view.backgroundColor=[UIColor colorWithRed:.045 green:.065 blue:.09 alpha:1];
    _events=[NSMutableArray array];_results=[NSMutableArray array];_formats=[NSMutableArray array];
    _cameraQueue=dispatch_queue_create("com.skunkjam.cameralab.capture",DISPATCH_QUEUE_SERIAL);
    _ci=[CIContext contextWithOptions:@{kCIContextCacheIntermediates:@NO}];
    _ar=[ARSession new];_ar.delegate=self;_ar.delegateQueue=dispatch_get_main_queue();
    _phase=Idle;_tracking=@"NO FRAME";_auxDescription=@"Not started";
    UIColor *dim=[UIColor colorWithWhite:.72 alpha:1];
    _headline=[self label:19 color:UIColor.whiteColor];_headline.text=@"SKUNKJAM / CAMERA LAB 2.0";
    _stage=[self label:13 color:UIColor.systemOrangeColor];_stage.text=@"READY • tap RUN TEST";
    _arImage=[self preview];_auxImage=[self preview];
    _arInfo=[self label:11 color:UIColor.whiteColor];_arInfo.text=@"ARKit world tracking";
    _auxInfo=[self label:11 color:UIColor.whiteColor];_auxInfo.text=@"Independent ultrawide";
    UIStackView *left=[self stack:@[_arImage,_arInfo] vertical:YES spacing:5];
    UIStackView *right=[self stack:@[_auxImage,_auxInfo] vertical:YES spacing:5];
    UIStackView *feeds=[self stack:@[left,right] vertical:NO spacing:10];feeds.distribution=UIStackViewDistributionFillEqually;
    _summary=[self label:14 color:dim];_summary.text=@"No result yet. Two previews alone do not count as a pass.";
    _details=[self label:11 color:dim];_details.text=@"Hold the phone by hand in a well-lit room. Slowly translate it side to side by 15–30 cm during every test. No controller required.";
    _start=[self button:@"RUN TEST" action:@selector(runPressed)];_copy=[self button:@"COPY REPORT" action:@selector(copyPressed)];
    UIStackView *buttons=[self stack:@[_start,_copy] vertical:NO spacing:10];buttons.distribution=UIStackViewDistributionFillEqually;
    UIStackView *layout=[self stack:@[_headline,_stage,feeds,_summary,_details,buttons] vertical:YES spacing:7];
    UIScrollView *scroll=[UIScrollView new];scroll.translatesAutoresizingMaskIntoConstraints=NO;[self.view addSubview:scroll];layout.translatesAutoresizingMaskIntoConstraints=NO;[scroll addSubview:layout];
    UILayoutGuide *safe=self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [scroll.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:12],[scroll.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-12],
        [scroll.topAnchor constraintEqualToAnchor:safe.topAnchor constant:5],[scroll.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-5],
        [layout.leadingAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.leadingAnchor],[layout.trailingAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.trailingAnchor],
        [layout.topAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.topAnchor],[layout.bottomAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.bottomAnchor],
        [layout.widthAnchor constraintEqualToAnchor:scroll.frameLayoutGuide.widthAnchor]
    ]];
    [_arImage.heightAnchor constraintEqualToConstant:120].active=YES;[_auxImage.heightAnchor constraintEqualToConstant:120].active=YES;
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(willResign:) name:UIApplicationWillResignActiveNotification object:nil];
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(auxEvent:) name:AVCaptureSessionWasInterruptedNotification object:nil];
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(auxEvent:) name:AVCaptureSessionInterruptionEndedNotification object:nil];
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(auxEvent:) name:AVCaptureSessionRuntimeErrorNotification object:nil];
    _timer=[NSTimer scheduledTimerWithTimeInterval:.25 target:self selector:@selector(tick) userInfo:nil repeats:YES];
}
- (void)event:(NSString *)s {if(_events.count<100)[_events addObject:[NSString stringWithFormat:@"%.2fs %@: %@",Now()-_phaseAt,[self phaseName],s]];}
- (NSString *)phaseName {
    switch(_phase){case Baseline:return @"ARKit baseline";case Concurrent:return @"ARKit + 0.5x";case Recovery:return @"ARKit recovery";case NativeUltra:return @"Native ARKit 0.5x";case Finished:return @"Complete";default:return @"Idle";}
}
- (void)runPressed {
    if(_running){[self abortTest:@"Stopped by user"];return;}
    AVAuthorizationStatus auth=[AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeVideo];
    if(auth==AVAuthorizationStatusNotDetermined){[AVCaptureDevice requestAccessForMediaType:AVMediaTypeVideo completionHandler:^(BOOL granted){dispatch_async(dispatch_get_main_queue(),^{if(granted)[self begin];else [self permissionDenied];});}];return;}
    if(auth!=AVAuthorizationStatusAuthorized){[self permissionDenied];return;}[self begin];
}
- (void)permissionDenied {_stage.text=@"CAMERA ACCESS DENIED";_stage.textColor=UIColor.systemRedColor;_report=@"INCONCLUSIVE: camera permission denied. Enable camera access in Settings.";}
- (void)begin {
    [_events removeAllObjects];[_results removeAllObjects];[_formats removeAllObjects];_report=nil;
    _wideFormat=nil;_ultraFormat=nil;_baselinePass=_dualPass=_recoveryPass=_nativePass=_dualEvaluated=_nativeEvaluated=_aborted=NO;
    _arInterrupted=_auxInterrupted=_auxFailed=NO;_arInterruptions=_auxInterruptions=0;_baselineWide=NO;_dualMotionMissing=NO;_arLast=_auxLast=_arTimestamp=_auxTimestamp=0;_arImage.image=nil;_auxImage.image=nil;
    if(!ARWorldTrackingConfiguration.isSupported){_stage.text=@"AR WORLD TRACKING UNSUPPORTED";_stage.textColor=UIColor.systemRedColor;_report=@"FAIL: ARWorldTrackingConfiguration not supported.";return;}
    for(ARVideoFormat *f in ARWorldTrackingConfiguration.supportedVideoFormats){
        NSString *type=f.captureDeviceType?:@"unknown";
        [_formats addObject:[NSString stringWithFormat:@"%@ %.0fx%.0f @ %ld fps",type,f.imageResolution.width,f.imageResolution.height,(long)f.framesPerSecond]];
        if([type isEqualToString:AVCaptureDeviceTypeBuiltInWideAngleCamera]&&!_wideFormat)_wideFormat=f;
        if([type isEqualToString:AVCaptureDeviceTypeBuiltInUltraWideCamera]&&!_ultraFormat)_ultraFormat=f;
    }
    _running=YES;[_start setTitle:@"STOP" forState:UIControlStateNormal];_summary.text=@"Testing actual frame flow and ARKit state…";_summary.textColor=UIColor.whiteColor;
    [self enter:Baseline];[self startAR:_wideFormat reset:YES];
}
- (void)startAR:(ARVideoFormat *)format reset:(BOOL)reset {
    ARWorldTrackingConfiguration *c=[ARWorldTrackingConfiguration new];
    c.worldAlignment=ARWorldAlignmentGravity;
    if(format)c.videoFormat=format;
    if(_phase==Baseline)_baselineWide=[c.videoFormat.captureDeviceType isEqualToString:AVCaptureDeviceTypeBuiltInWideAngleCamera];
    [_ar runWithConfiguration:c options:reset?(ARSessionRunOptionResetTracking|ARSessionRunOptionRemoveExistingAnchors):0];
    [self event:[NSString stringWithFormat:@"AR config %@ %ld fps",c.videoFormat.captureDeviceType,(long)c.videoFormat.framesPerSecond]];
}
- (void)enter:(LabPhase)p {
    _phase=p;_phaseAt=Now();_sampleAt=_phaseAt;_samples=_good=_streak=_best=_arFrames=_auxFrames=0;_sampleSeconds=0;_minAR=_minAux=1e6;
    _prevAR=_arCount;_prevAux=_auxCount;_hasPosition=NO;_movement=0;_arHz=_auxHz=0;
    _stage.textColor=UIColor.systemOrangeColor;_stage.text=[self phaseName];
    if(p==Concurrent){_auxFailed=_auxInterrupted=NO;_auxLast=0;_auxTimestamp=0;_auxImage.image=nil;[self startAux];}
    if(p==Recovery){[self stopAuxThen:^{if(self->_running&&self->_phase==Recovery)[self startAR:self->_wideFormat reset:NO];}];}
    if(p==NativeUltra){_arLast=0;_arTimestamp=0;_arImage.image=nil;[self startAR:_ultraFormat reset:YES];}
}
- (void)startAux {
    NSUInteger gen=++_generation;_auxDescription=@"Starting ultrawide…";
    dispatch_async(_cameraQueue,^{
        AVCaptureDevice *device=[AVCaptureDevice defaultDeviceWithDeviceType:AVCaptureDeviceTypeBuiltInUltraWideCamera mediaType:AVMediaTypeVideo position:AVCaptureDevicePositionBack];
        if(!device){dispatch_async(dispatch_get_main_queue(),^{if(gen==self->_generation){self->_auxFailed=YES;self->_auxDescription=@"No rear ultrawide device";[self event:self->_auxDescription];}});return;}
        AVCaptureSession *s=[AVCaptureSession new];[s beginConfiguration];
        if([s canSetSessionPreset:AVCaptureSessionPreset640x480])s.sessionPreset=AVCaptureSessionPreset640x480;
        NSError *error=nil;AVCaptureDeviceInput *in=[AVCaptureDeviceInput deviceInputWithDevice:device error:&error];
        AVCaptureVideoDataOutput *out=[AVCaptureVideoDataOutput new];out.alwaysDiscardsLateVideoFrames=YES;
        out.videoSettings=@{(__bridge NSString *)kCVPixelBufferPixelFormatTypeKey:@(kCVPixelFormatType_420YpCbCr8BiPlanarFullRange)};
        if(!in||![s canAddInput:in]){[s commitConfiguration];NSString *why=error.localizedDescription?:@"Cannot add ultrawide input";dispatch_async(dispatch_get_main_queue(),^{if(gen==self->_generation){self->_auxFailed=YES;self->_auxDescription=why;[self event:why];}});return;}
        [s addInput:in];
        if(![s canAddOutput:out]){[s commitConfiguration];dispatch_async(dispatch_get_main_queue(),^{if(gen==self->_generation){self->_auxFailed=YES;self->_auxDescription=@"Cannot add video output";[self event:self->_auxDescription];}});return;}
        [s addOutput:out];[out setSampleBufferDelegate:self queue:self->_cameraQueue];
        AVCaptureConnection *connection=[out connectionWithMediaType:AVMediaTypeVideo];
        if(connection.isVideoOrientationSupported)connection.videoOrientation=AVCaptureVideoOrientationLandscapeRight;
        [s commitConfiguration];
        __block BOOL accepted=NO;
        dispatch_sync(dispatch_get_main_queue(),^{if(gen==self->_generation&&self->_running&&self->_phase==Concurrent){self->_aux=s;self->_auxOutput=out;accepted=YES;}});
        if(!accepted){[out setSampleBufferDelegate:nil queue:NULL];return;}
        [s startRunning];
        BOOL ok=s.isRunning;float fov=device.activeFormat.videoFieldOfView;NSString *name=device.localizedName;
        dispatch_async(dispatch_get_main_queue(),^{if(gen==self->_generation){self->_auxFailed=!ok;self->_auxFov=fov;self->_auxDescription=[NSString stringWithFormat:@"%@ • %@",name,ok?@"running":@"failed to start"];[self event:self->_auxDescription];}});
    });
}
- (void)stopAuxThen:(void(^)(void))completion {
    ++_generation;
    dispatch_async(_cameraQueue,^{
        __block AVCaptureSession *s;__block AVCaptureVideoDataOutput *out;
        dispatch_sync(dispatch_get_main_queue(),^{s=self->_aux;out=self->_auxOutput;self->_aux=nil;self->_auxOutput=nil;});
        [out setSampleBufferDelegate:nil queue:NULL];[s stopRunning];
        dispatch_async(dispatch_get_main_queue(),^{self->_auxDescription=@"Stopped";self->_auxImage.image=nil;self->_auxLast=0;if(completion)completion();});
    });
}
- (UIImage *)imageFrom:(CVPixelBufferRef)pixel {
    if(!pixel)return nil;
    CIImage *im=[CIImage imageWithCVPixelBuffer:pixel];
    CGRect e=im.extent;if(e.size.width<=0||e.size.height<=0)return nil;
    CGFloat scale=MIN(1,400/e.size.width);
    im=[im imageByApplyingTransform:CGAffineTransformMakeScale(scale,scale)];
    CGImageRef cg=[_ci createCGImage:im fromRect:im.extent];
    if(!cg)return nil;UIImage *u=[UIImage imageWithCGImage:cg];CGImageRelease(cg);return u;
}
- (void)session:(ARSession *)session didUpdateFrame:(ARFrame *)frame {
    if(!_running||frame.timestamp<=_arTimestamp)return;
    double now=Now();if(now-frame.timestamp>.35||frame.timestamp-now>.1)return;_arTimestamp=frame.timestamp;_arLast=frame.timestamp;_arCount++;
    _tracking=TrackingName(frame.camera);_arInterrupted=NO;
    float fx=frame.camera.intrinsics.columns[0].x;_arFov=fx>0?2*atan(frame.camera.imageResolution.width/(2*fx))*180/M_PI:0;
    simd_float3 p=frame.camera.transform.columns[3].xyz;
    if(frame.camera.trackingState==ARTrackingStateNormal){if(!_hasPosition){_firstPosition=p;_hasPosition=YES;}_movement=fmaxf(_movement,simd_distance(_firstPosition,p));}
    if(now-_arPreviewAt>.25){_arPreviewAt=now;_arImage.image=[self imageFrom:frame.capturedImage];}
}
- (void)captureOutput:(AVCaptureOutput *)output didOutputSampleBuffer:(CMSampleBufferRef)sample fromConnection:(AVCaptureConnection *)connection {
    double now=Now(),pts=CMTimeGetSeconds(CMSampleBufferGetPresentationTimeStamp(sample));
    UIImage *image=nil;
    if(now-_auxPreviewAt>.25){_auxPreviewAt=now;image=[self imageFrom:CMSampleBufferGetImageBuffer(sample)];}
    dispatch_async(dispatch_get_main_queue(),^{
        if(!self->_running||self->_phase!=Concurrent||output!=self->_auxOutput||!isfinite(pts)||pts<=self->_auxTimestamp)return;
        self->_auxTimestamp=pts;self->_auxLast=now;self->_auxCount++;if(image)self->_auxImage.image=image;
    });
}
- (void)sessionWasInterrupted:(ARSession *)session {if(_running){_arInterrupted=YES;_arInterruptions++;[self event:@"ARKit interrupted"];}}
- (void)sessionInterruptionEnded:(ARSession *)session {if(_running){_arInterrupted=NO;[self event:@"ARKit interruption ended"];}}
- (void)session:(ARSession *)session didFailWithError:(NSError *)error {if(_running){_arInterrupted=YES;[self event:[@"ARKit error: " stringByAppendingString:error.localizedDescription]];}}
- (void)auxEvent:(NSNotification *)n {
    dispatch_async(dispatch_get_main_queue(),^{
        if(!self->_running||n.object!=self->_aux)return;
        if([n.name isEqualToString:AVCaptureSessionWasInterruptedNotification]){self->_auxInterrupted=YES;self->_auxInterruptions++;[self event:[NSString stringWithFormat:@"Aux interrupted: %@",n.userInfo[AVCaptureSessionInterruptionReasonKey]?:@"unknown"]];}
        else if([n.name isEqualToString:AVCaptureSessionInterruptionEndedNotification]){self->_auxInterrupted=NO;[self event:@"Aux interruption ended"];}
        else {self->_auxFailed=YES;[self event:[NSString stringWithFormat:@"Aux runtime error: %@",n.userInfo[AVCaptureSessionErrorKey]?:@"unknown"]];}
    });
}
- (void)tick {
    if(!_running)return;
    double now=Now(),elapsed=now-_phaseAt,dt=now-_sampleAt;
    NSUInteger da=_arCount-_prevAR,du=_auxCount-_prevAux;
    _prevAR=_arCount;_prevAux=_auxCount;_sampleAt=now;
    _arHz=dt>0?da/dt:0;_auxHz=dt>0?du/dt:0;
    BOOL arFresh=_arLast>0&&now-_arLast<.30&&_arHz>=15&&!_arInterrupted&&[_tracking isEqualToString:@"NORMAL"];
    BOOL auxFresh=_auxLast>0&&now-_auxLast<.30&&_auxHz>=10&&!_auxInterrupted&&!_auxFailed;
    BOOL dual=_phase==Concurrent;
    double grace=dual?5:3,duration=dual?20:12;
    if(elapsed>=grace){
        _samples++;_sampleSeconds+=dt;_arFrames+=da;_auxFrames+=du;_minAR=fmin(_minAR,_arHz);_minAux=fmin(_minAux,_auxHz);
        if(arFresh&&(!dual||auxFresh)){_good++;_streak++;_best=MAX(_best,_streak);}else _streak=0;
    }
    _stage.text=[NSString stringWithFormat:@"%@  •  %.0fs remaining",[self phaseName],fmax(0,duration-elapsed)];
    _arInfo.text=[NSString stringWithFormat:@"ARKit  %.0f FPS  |  %.0f° est.\n%@  |  motion %.1f cm",_arHz,_arFov,_arLast>0&&now-_arLast<.30?_tracking:@"STALE / NO FRAME",_movement*100];
    _arInfo.textColor=arFresh?UIColor.systemGreenColor:UIColor.systemOrangeColor;
    _auxInfo.text=[NSString stringWithFormat:@"0.5x  %.0f FPS  |  %.0f° spec.\n%@",_auxHz,_auxFov,_auxDescription?:@""];
    _auxInfo.textColor=auxFresh?UIColor.systemGreenColor:UIColor.systemOrangeColor;
    _details.text=[NSString stringWithFormat:@"Normal live samples: %lu/%lu. Move phone side to side (15–30 cm). Native ultrawide format: %@.",(unsigned long)_good,(unsigned long)_samples,_ultraFormat?@"YES":@"NO"];
    if(elapsed<duration)return;
    BOOL flowOK=_samples>=24&&_good>=(NSUInteger)ceil(_samples*.9)&&_best>=12;
    BOOL pass=flowOK&&_movement>=.05f;
    if(_phase==Concurrent)_dualMotionMissing=flowOK&&!pass;
    NSString *line=[NSString stringWithFormat:@"%@: %@ | good %lu/%lu | avg AR %.1f fps | avg AUX %.1f fps | motion %.1f cm",[self phaseName],pass?@"PASS":flowOK?@"INCONCLUSIVE: MOVE PHONE MORE":@"FAIL",(unsigned long)_good,(unsigned long)_samples,_sampleSeconds>0?_arFrames/_sampleSeconds:0,_sampleSeconds>0?_auxFrames/_sampleSeconds:0,_movement*100];
    [_results addObject:line];
    if(_phase==Baseline){_baselinePass=pass;[self enter:Concurrent];}
    else if(_phase==Concurrent){_dualEvaluated=YES;_dualPass=pass;[self enter:Recovery];}
    else if(_phase==Recovery){_recoveryPass=pass;if(_ultraFormat)[self enter:NativeUltra];else [self finish];}
    else if(_phase==NativeUltra){_nativeEvaluated=YES;_nativePass=pass;[self finish];}
}
- (void)finish {
    _running=NO;[_ar pause];[self stopAuxThen:nil];_phase=Finished;
    BOOL concurrentOK=_baselineWide&&_baselinePass&&_dualEvaluated&&_dualPass&&_recoveryPass;
    BOOL inconclusive=!_baselineWide||!_baselinePass||_dualMotionMissing;
    BOOL nativeOK=_nativeEvaluated&&_nativePass;
    NSString *verdict=_aborted?@"INCONCLUSIVE — test stopped":concurrentOK?@"PASS — concurrent cameras":nativeOK?@"PASS — native ultrawide ARKit":inconclusive?@"INCONCLUSIVE — check report":@"FAIL — concurrent capture";
    _stage.text=verdict;_stage.textColor=_aborted?UIColor.systemOrangeColor:(concurrentOK||nativeOK)?UIColor.systemGreenColor:inconclusive?UIColor.systemOrangeColor:UIColor.systemRedColor;
    NSString *native=_ultraFormat?(_nativeEvaluated?(_nativePass?@"PASS":@"FAIL"):@"NOT TESTED"):@"NOT EXPOSED";
    NSString *dual=!_dualEvaluated?@"NOT TESTED":inconclusive?@"INCONCLUSIVE":concurrentOK?@"PASS":@"FAIL";
    _summary.text=[NSString stringWithFormat:@"Simultaneous 1x + 0.5x: %@\nNative 0.5x ARKit: %@\nARKit recovery: %@",dual,native,_recoveryPass?@"PASS":@"NOT VERIFIED"];
    _summary.textColor=_stage.textColor;
    _details.text=@"Tap COPY REPORT and paste the text into chat. No video or diagnostic data is transmitted.";
    [_start setTitle:@"RUN AGAIN" forState:UIControlStateNormal];
    _report=[NSString stringWithFormat:@"SkunkJam Camera Lab 2.0\n%@\nDevice: %@ | iOS %@\nMultiCam capability: %@\nConcurrent: %@ | Native: %@\nAR interruptions: %lu | Aux interruptions: %lu\nThermal state: %ld\nCriteria: fresh AR >=15 fps, NORMAL; aux >=10 fps; >=90%% good quarter-second samples, >=12 consecutive; verified wide baseline and recovery required for concurrent pass; at least 5 cm reported translation in each passing stage.\n\nSTAGES\n%@\n\nWORLD TRACKING FORMATS\n%@\n\nEVENTS\n%@\n\nShort camera feasibility test only; does not validate tracking accuracy or game integration.",verdict,UIDevice.currentDevice.model,UIDevice.currentDevice.systemVersion,AVCaptureMultiCamSession.isMultiCamSupported?@"YES":@"NO",dual,native,(unsigned long)_arInterruptions,(unsigned long)_auxInterruptions,(long)NSProcessInfo.processInfo.thermalState,[_results componentsJoinedByString:@"\n"],[_formats componentsJoinedByString:@"\n"],[_events componentsJoinedByString:@"\n"]];
}
- (void)abortTest:(NSString *)reason {if(!_running)return;_aborted=YES;[self event:reason];[self finish];}
- (void)willResign:(NSNotification *)n {if(_running)[self abortTest:@"App left foreground"];}
- (void)copyPressed {
    if(!_report){_details.text=@"Finish the test first to generate a report.";return;}
    UIPasteboard.generalPasteboard.string=_report;_details.text=@"Report copied. Paste into ChatGPT.";
}
- (BOOL)prefersStatusBarHidden{return YES;}
@end

@interface AppDelegate:UIResponder<UIApplicationDelegate>
@property(nonatomic,strong) UIWindow *window;
@end
@implementation AppDelegate
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)options {
    self.window=[[UIWindow alloc]initWithFrame:UIScreen.mainScreen.bounds];self.window.rootViewController=[CameraLab new];[self.window makeKeyAndVisible];return YES;
}
@end
int main(int argc,char **argv){@autoreleasepool{return UIApplicationMain(argc,argv,nil,NSStringFromClass(AppDelegate.class));}}
