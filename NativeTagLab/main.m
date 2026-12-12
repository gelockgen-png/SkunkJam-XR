#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <simd/simd.h>
#import <QuartzCore/QuartzCore.h>
#include <string.h>
#include <math.h>
#include <stdint.h>

extern int sj_apriltag_detect(const uint8_t *,int,int,double,double,double,double,double,double *);
static const double TagSize = 0.048;

@interface TagFrame : NSObject
@property(nonatomic,strong) UIImage *image;
@property(nonatomic,assign) BOOL found;
@property(nonatomic,assign) BOOL calibrated;
@property(nonatomic,assign) BOOL valid;
@property(nonatomic,assign) double fx,fy,cx,cy,computeMs,x,y,z,pitch,yaw,roll,delta;
@property(nonatomic,assign) NSInteger width,height;
@property(nonatomic,assign) NSTimeInterval captured;
@property(nonatomic,strong) NSArray<NSValue *> *points;
@end
@implementation TagFrame
@end

@interface TagCanvas : UIView
@property(nonatomic,strong) TagFrame *tagFrame;
@end
@implementation TagCanvas
- (void)drawRect:(CGRect)rect {
    [UIColor.blackColor setFill]; UIRectFill(self.bounds);
    TagFrame *f=self.tagFrame;
    if(!f.image) return;
    CGFloat scale=MIN(self.bounds.size.width/f.width,self.bounds.size.height/f.height);
    CGRect r=CGRectMake((self.bounds.size.width-f.width*scale)/2,
                        (self.bounds.size.height-f.height*scale)/2,f.width*scale,f.height*scale);
    [f.image drawInRect:r];
    if(!f.found || f.points.count!=8) return;
    CGContextRef c=UIGraphicsGetCurrentContext();
    CGContextSaveGState(c);
    CGContextClipToRect(c,r);
    CGContextSetLineWidth(c,2);
    for(int i=0;i<8;i++) for(int bit=1;bit<=4;bit*=2) if(!(i&bit)){
        CGPoint a=f.points[i].CGPointValue,b=f.points[i|bit].CGPointValue;
        CGContextSetStrokeColorWithColor(c,(bit==4?[UIColor colorWithRed:0.15 green:0.8 blue:1 alpha:1]:
            [UIColor colorWithRed:0.25 green:1 blue:0.55 alpha:1]).CGColor);
        CGContextMoveToPoint(c,r.origin.x+a.x*scale,r.origin.y+a.y*scale);
        CGContextAddLineToPoint(c,r.origin.x+b.x*scale,r.origin.y+b.y*scale);
        CGContextStrokePath(c);
    }
    CGContextRestoreGState(c);
}
@end

@interface TagController : UIViewController <AVCaptureVideoDataOutputSampleBufferDelegate>
@end
@implementation TagController {
    AVCaptureSession *_session;
    AVCaptureVideoDataOutput *_output;
    AVCaptureDevice *_device;
    dispatch_queue_t _queue;
    dispatch_semaphore_t _uiSlot;
    TagCanvas *_canvas;
    UILabel *_status,*_readout,*_info;
    NSTimer *_timer;
    NSTimeInterval _lastScan,_rateStart,_lastShown;
    int _scanCount,_hitCount;
    double _scanHz,_hitHz,_px,_py,_pz;
    BOOL _previous;
    BOOL _cameraReady;
}
- (UILabel *)label:(CGFloat)size color:(UIColor *)color {
    UILabel *l=[UILabel new]; l.numberOfLines=0; l.textColor=color;
    l.font=[UIFont monospacedSystemFontOfSize:size weight:UIFontWeightMedium];
    return l;
}
- (void)viewDidLoad {
    [super viewDidLoad];
    self.view.backgroundColor=[UIColor colorWithRed:.045 green:.065 blue:.09 alpha:1];
    UIColor *dim=[UIColor colorWithWhite:.72 alpha:1];
    UILabel *header=[self label:17 color:UIColor.whiteColor];
    header.text=@"SKUNKJAM XR  /  OPTICAL LAB";
    _canvas=[TagCanvas new]; _canvas.backgroundColor=UIColor.blackColor;
    _canvas.layer.cornerRadius=12; _canvas.clipsToBounds=YES;
    _status=[self label:15 color:UIColor.systemOrangeColor]; _status.text=@"Waiting for camera";
    _readout=[self label:13 color:UIColor.whiteColor]; _readout.text=@"Pose unavailable";
    _info=[self label:11 color:dim]; _info.text=@"36h11 / ID 0\n48 mm black-border width\nTest the detached tag first.";
    UIStackView *panel=[[UIStackView alloc] initWithArrangedSubviews:@[_status,_readout,_info]];
    panel.axis=UILayoutConstraintAxisVertical;panel.spacing=12;panel.alignment=UIStackViewAlignmentFill;
    UIStackView *body=[[UIStackView alloc] initWithArrangedSubviews:@[_canvas,panel]];
    body.axis=UILayoutConstraintAxisHorizontal;body.spacing=12;body.alignment=UIStackViewAlignmentFill;
    UIStackView *layout=[[UIStackView alloc] initWithArrangedSubviews:@[header,body]];
    layout.axis=UILayoutConstraintAxisVertical;layout.spacing=10;
    layout.translatesAutoresizingMaskIntoConstraints=NO;[self.view addSubview:layout];
    UILayoutGuide *safe=self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [layout.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:12],
        [layout.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-12],
        [layout.topAnchor constraintEqualToAnchor:safe.topAnchor constant:8],
        [layout.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-8],
        [panel.widthAnchor constraintEqualToConstant:235],
        [header.heightAnchor constraintEqualToConstant:26]
    ]];
    _queue=dispatch_queue_create("xr.optical.camera",DISPATCH_QUEUE_SERIAL);
    _uiSlot=dispatch_semaphore_create(1);
    _timer=[NSTimer scheduledTimerWithTimeInterval:.2 repeats:YES block:^(NSTimer *t){
        if(self->_cameraReady && CACurrentMediaTime()-self->_lastShown>.65){
            self->_status.text=@"NO RECENT FRAME";
            self->_status.textColor=UIColor.systemOrangeColor;
            self->_readout.text=@"Pose unavailable";
            self->_canvas.tagFrame=nil;[self->_canvas setNeedsDisplay];
        }
    }];
    AVAuthorizationStatus auth=[AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeVideo];
    if(auth==AVAuthorizationStatusAuthorized) [self startCamera];
    else if(auth==AVAuthorizationStatusNotDetermined){
        [AVCaptureDevice requestAccessForMediaType:AVMediaTypeVideo completionHandler:^(BOOL granted){
            dispatch_async(dispatch_get_main_queue(), ^{
                if(granted)[self startCamera];
                else self->_status.text=@"Camera permission denied";
            });
        }];
    } else _status.text=@"Enable camera in iOS Settings";
}
- (void)failure:(NSString *)s {
    dispatch_async(dispatch_get_main_queue(),^{self->_status.text=s;self->_status.textColor=UIColor.systemOrangeColor;});
}
- (void)startCamera {
    dispatch_async(_queue,^{
        self->_session=[AVCaptureSession new];[self->_session beginConfiguration];
        if([self->_session canSetSessionPreset:AVCaptureSessionPreset1280x720])
            self->_session.sessionPreset=AVCaptureSessionPreset1280x720;
        self->_device=[AVCaptureDevice defaultDeviceWithDeviceType:AVCaptureDeviceTypeBuiltInWideAngleCamera
            mediaType:AVMediaTypeVideo position:AVCaptureDevicePositionBack];
        if(!self->_device){[self->_session commitConfiguration];[self failure:@"Rear camera unavailable"];return;}
        NSError *error=nil;AVCaptureDeviceInput *input=[AVCaptureDeviceInput deviceInputWithDevice:self->_device error:&error];
        if(!input || ![self->_session canAddInput:input]){
            [self->_session commitConfiguration];[self failure:error.localizedDescription?:@"Camera input failed"];return;
        }
        [self->_session addInput:input];
        self->_output=[AVCaptureVideoDataOutput new];
        self->_output.alwaysDiscardsLateVideoFrames=YES;
        self->_output.videoSettings=@{(__bridge NSString *)kCVPixelBufferPixelFormatTypeKey:@(kCVPixelFormatType_420YpCbCr8BiPlanarFullRange)};
        [self->_output setSampleBufferDelegate:self queue:self->_queue];
        if(![self->_session canAddOutput:self->_output]){
            [self->_session commitConfiguration];[self failure:@"Camera output failed"];return;
        }
        [self->_session addOutput:self->_output];
        AVCaptureConnection *connection=[self->_output connectionWithMediaType:AVMediaTypeVideo];
        if(connection.isVideoOrientationSupported) connection.videoOrientation=AVCaptureVideoOrientationLandscapeRight;
        if(connection.isCameraIntrinsicMatrixDeliverySupported) connection.cameraIntrinsicMatrixDeliveryEnabled=YES;
        [self->_session commitConfiguration];
        self->_rateStart=CACurrentMediaTime();
        [self->_session startRunning];
        dispatch_async(dispatch_get_main_queue(),^{
            self->_cameraReady=self->_session.isRunning;
            self->_lastShown=CACurrentMediaTime();
            self->_status.text=self->_cameraReady?@"SEARCHING FOR ID 0":@"Camera failed to start";
        });
    });
}
- (void)captureOutput:(AVCaptureOutput *)output didOutputSampleBuffer:(CMSampleBufferRef)sample
       fromConnection:(AVCaptureConnection *)connection {
    @autoreleasepool {
        NSTimeInterval now=CACurrentMediaTime();
        if(now-_lastScan<.05 || dispatch_semaphore_wait(_uiSlot,DISPATCH_TIME_NOW)!=0)return;
        _lastScan=now;
        CVPixelBufferRef pixel=CMSampleBufferGetImageBuffer(sample);
        if(!pixel || CVPixelBufferGetPlaneCount(pixel)<1 ||
           CVPixelBufferLockBaseAddress(pixel,kCVPixelBufferLock_ReadOnly)!=kCVReturnSuccess){
            dispatch_semaphore_signal(_uiSlot);return;
        }
        size_t sw=CVPixelBufferGetWidthOfPlane(pixel,0),sh=CVPixelBufferGetHeightOfPlane(pixel,0);
        size_t stride=CVPixelBufferGetBytesPerRowOfPlane(pixel,0);
        const uint8_t *src=CVPixelBufferGetBaseAddressOfPlane(pixel,0);
        if(!src || sw<16 || sh<16){
            CVPixelBufferUnlockBaseAddress(pixel,kCVPixelBufferLock_ReadOnly);
            dispatch_semaphore_signal(_uiSlot);return;
        }
        int w=(int)MIN(sw,960),h=(int)lround(sh*(double)w/sw);
        NSMutableData *data=[NSMutableData dataWithLength:(size_t)w*h];
        uint8_t *gray=data.mutableBytes;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            gray[y*w+x]=src[(size_t)((y+.5)*sh/h)*stride+(size_t)((x+.5)*sw/w)];
        CVPixelBufferUnlockBaseAddress(pixel,kCVPixelBufferLock_ReadOnly);
        double sx=w/(double)sw,sy=h/(double)sh;
        double fov=_device.activeFormat.videoFieldOfView;
        if(fov<10 || fov>170)fov=60;
        TagFrame *frame=[TagFrame new];
        frame.width=w;frame.height=h;frame.captured=now;
        frame.fx=frame.fy=w/(2*tan(fov*M_PI/360));
        frame.cx=(w-1)*.5;frame.cy=(h-1)*.5;
        CFTypeRef attachment=CMGetAttachment(sample,kCMSampleBufferAttachmentKey_CameraIntrinsicMatrix,NULL);
        if(attachment && CFGetTypeID(attachment)==CFDataGetTypeID() &&
           CFDataGetLength((CFDataRef)attachment)>=sizeof(matrix_float3x3)){
            matrix_float3x3 K;memcpy(&K,CFDataGetBytePtr((CFDataRef)attachment),sizeof(K));
            double fx=K.columns[0].x,fy=K.columns[1].y,cx=K.columns[2].x,cy=K.columns[2].y;
            if(fx>0 && fy>0 && cx>=0 && cy>=0 && cx<sw && cy<sh){
                frame.fx=fx*sx;frame.fy=fy*sy;frame.cx=(cx+.5)*sx-.5;frame.cy=(cy+.5)*sy-.5;
                frame.calibrated=YES;
            }
        }
        double pose[13]={0};
        NSTimeInterval start=CACurrentMediaTime();
        int result=sj_apriltag_detect(gray,w,h,frame.fx,frame.fy,frame.cx,frame.cy,TagSize,pose);
        frame.computeMs=(CACurrentMediaTime()-start)*1000;
        frame.valid=result>=0;frame.found=result==1;
        if(frame.found){
            frame.x=pose[0];frame.y=-pose[1];frame.z=pose[2];
            frame.pitch=atan2(-pose[10],pose[11])*180/M_PI;
            frame.yaw=asin(fmax(-1,fmin(1,-pose[9])))*180/M_PI;
            frame.roll=atan2(-pose[6],pose[3])*180/M_PI;
            frame.delta=_previous?sqrt(pow(frame.x-_px,2)+pow(frame.y-_py,2)+pow(frame.z-_pz,2))*1000:0;
            _px=frame.x;_py=frame.y;_pz=frame.z;_previous=YES;
            NSMutableArray *points=[NSMutableArray arrayWithCapacity:8];
            for(int i=0;i<8;i++){
                double x=(i&1)?TagSize/2:-TagSize/2,y=(i&2)?TagSize/2:-TagSize/2,z=(i&4)?-TagSize:0;
                double X=pose[0]+pose[3]*x+pose[4]*y+pose[5]*z;
                double Y=pose[1]+pose[6]*x+pose[7]*y+pose[8]*z;
                double Z=pose[2]+pose[9]*x+pose[10]*y+pose[11]*z;
                if(Z<=.01){[points removeAllObjects];break;}
                [points addObject:[NSValue valueWithCGPoint:CGPointMake(frame.fx*X/Z+frame.cx,frame.fy*Y/Z+frame.cy)]];
            }
            frame.points=points;
        }else _previous=NO;
        CGDataProviderRef provider=CGDataProviderCreateWithCFData((__bridge CFDataRef)data);
        CGColorSpaceRef cs=CGColorSpaceCreateDeviceGray();
        CGImageRef image=CGImageCreate(w,h,8,8,w,cs,kCGImageAlphaNone,provider,NULL,false,kCGRenderingIntentDefault);
        if(image){frame.image=[UIImage imageWithCGImage:image];CGImageRelease(image);}
        CGColorSpaceRelease(cs);CGDataProviderRelease(provider);
        _scanCount++;if(frame.found)_hitCount++;
        double elapsed=now-_rateStart;
        if(elapsed>=1){_scanHz=_scanCount/elapsed;_hitHz=_hitCount/elapsed;_scanCount=_hitCount=0;_rateStart=now;}
        double hz=_scanHz,hit=_hitHz;
        dispatch_async(dispatch_get_main_queue(), ^{
            self->_lastShown=CACurrentMediaTime();
            self->_canvas.tagFrame=frame;[self->_canvas setNeedsDisplay];
            self->_status.text=frame.found?@"LOCKED • ID 0":(frame.valid?@"SEARCHING FOR ID 0":@"DETECTOR ERROR");
            self->_status.textColor=frame.found?UIColor.systemGreenColor:UIColor.systemOrangeColor;
            NSString *poseText=frame.found?[NSString stringWithFormat:
                @"X  %+7.1f mm\nY  %+7.1f mm\nZ  %+7.1f mm\n\nPitch %+6.1f°\nYaw   %+6.1f°\nRoll  %+6.1f°\n\nRange %.1f cm\nDelta %.1f mm",
                frame.x*1000,frame.y*1000,frame.z*1000,frame.pitch,frame.yaw,frame.roll,
                sqrt(frame.x*frame.x+frame.y*frame.y+frame.z*frame.z)*100,frame.delta]:@"Pose unavailable";
            self->_readout.text=poseText;
            self->_info.text=[NSString stringWithFormat:@"36h11 / ID 0 / 48 mm\n%@ intrinsics\nScan %.1f Hz | lock %.1f Hz\nDetector %.1f ms\nResult age %.0f ms",
                frame.calibrated?@"Camera":@"Approximate",hz,hit,frame.computeMs,(CACurrentMediaTime()-frame.captured)*1000];
            dispatch_semaphore_signal(self->_uiSlot);
        });
    }
}
- (BOOL)prefersStatusBarHidden{return YES;}
@end

@interface AppDelegate : UIResponder <UIApplicationDelegate>
@property(nonatomic,strong) UIWindow *window;
@end
@implementation AppDelegate
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)options {
    self.window=[[UIWindow alloc] initWithFrame:UIScreen.mainScreen.bounds];
    self.window.rootViewController=[TagController new];
    [self.window makeKeyAndVisible];
    return YES;
}
@end
int main(int argc,char **argv){@autoreleasepool{return UIApplicationMain(argc,argv,nil,NSStringFromClass(AppDelegate.class));}}
