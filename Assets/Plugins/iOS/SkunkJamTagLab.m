#import <Foundation/Foundation.h>
#import <ARKit/ARKit.h>
#import <objc/runtime.h>
#import <QuartzCore/QuartzCore.h>
#import <CoreVideo/CoreVideo.h>
#import <simd/simd.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
// Only observes the Unity-owned AR session. No camera restart, no native overlay.
extern int sj_apriltag_detect(const uint8_t *,int,int,double,double,double,double,double,double *);
static __weak ARSession *observed;
static NSObject *lock;
static dispatch_queue_t worker;
static BOOL active,busy;
static unsigned generation,serial;
static double lastFrame,lastScan,lastSeen;
static float value[8];
@interface ARSession (SJ012Observation)
-(void)sj012_run:(ARConfiguration*)c;
-(void)sj012_run:(ARConfiguration*)c options:(ARSessionRunOptions)o;
@end
@implementation ARSession (SJ012Observation)
-(void)sj012_run:(ARConfiguration*)c {observed=self;[self sj012_run:c];}
-(void)sj012_run:(ARConfiguration*)c options:(ARSessionRunOptions)o {observed=self;[self sj012_run:c options:o];}
@end
@interface SJ012Observer:NSObject @end
@implementation SJ012Observer
+(void)load {
 lock=[NSObject new];worker=dispatch_queue_create("com.skunkjam.optical",DISPATCH_QUEUE_SERIAL);
 Method a=class_getInstanceMethod(ARSession.class,@selector(runWithConfiguration:)),b=class_getInstanceMethod(ARSession.class,@selector(sj012_run:));
 if(a&&b)method_exchangeImplementations(a,b);
 a=class_getInstanceMethod(ARSession.class,@selector(runWithConfiguration:options:));b=class_getInstanceMethod(ARSession.class,@selector(sj012_run:options:));
 if(a&&b)method_exchangeImplementations(a,b);
}
@end
static void schedule(void){
 @synchronized(lock){
  if(!active||busy||CACurrentMediaTime()-lastScan<.033)return;
  busy=YES;lastScan=CACurrentMediaTime();
 }
 dispatch_async(dispatch_get_main_queue(),^{
  ARFrame *frame=observed.currentFrame;unsigned token;
  @synchronized(lock){
   token=generation;
   if(!active||!frame||frame.timestamp==lastFrame||frame.camera.trackingState!=ARTrackingStateNormal){busy=NO;return;}
   lastFrame=frame.timestamp;
  }
  dispatch_async(worker,^{@autoreleasepool{
   CVPixelBufferRef image=frame.capturedImage;double p[13]={0};int found=0;
   if(image&&CVPixelBufferGetPlaneCount(image)>0&&CVPixelBufferLockBaseAddress(image,kCVPixelBufferLock_ReadOnly)==kCVReturnSuccess){
    size_t sw=CVPixelBufferGetWidthOfPlane(image,0),sh=CVPixelBufferGetHeightOfPlane(image,0),stride=CVPixelBufferGetBytesPerRowOfPlane(image,0);
    const uint8_t *src=CVPixelBufferGetBaseAddressOfPlane(image,0);
    if(src&&sw&&sh){int w=(int)MIN(sw,960),h=(int)lround((double)sh*w/sw);uint8_t *gray=malloc((size_t)w*h);
     if(gray){for(int y=0;y<h;y++)for(int x=0;x<w;x++)gray[y*w+x]=src[(size_t)y*sh/h*stride+(size_t)x*sw/w];
      matrix_float3x3 k=frame.camera.intrinsics;
      found=sj_apriltag_detect(gray,w,h,k.columns[0].x*w/sw,k.columns[1].y*h/sh,k.columns[2].x*w/sw,k.columns[2].y*h/sh,.0472,p);free(gray);}
    }
    CVPixelBufferUnlockBaseAddress(image,kCVPixelBufferLock_ReadOnly);
   }
   // OpenCV camera basis to ARKit camera basis, then into the captured frame's session space.
   if(found==1&&p[2]>.08&&p[2]<2.5&&isfinite(p[12])){
    simd_float4x4 cam=frame.camera.transform;
    simd_float4 pos=simd_mul(cam,(simd_float4){p[0],-p[1],-p[2],1});
    matrix_float3x3 local,world;
    local.columns[0]=(simd_float3){p[3],-p[6],-p[9]};local.columns[1]=(simd_float3){p[4],-p[7],-p[10]};local.columns[2]=(simd_float3){p[5],-p[8],-p[11]};
    for(int i=0;i<3;i++)world.columns[i]=cam.columns[i].xyz;
    simd_quatf q=simd_quaternion(simd_mul(world,local));
    // Unity's AR session uses the reflected Z coordinate system.
    @synchronized(lock){if(active&&token==generation){value[0]=pos.x;value[1]=pos.y;value[2]=-pos.z;value[3]=-q.vector.x;value[4]=-q.vector.y;value[5]=q.vector.z;value[6]=q.vector.w;value[7]=(float)p[12];lastSeen=frame.timestamp;serial++;}}
   }
   @synchronized(lock){busy=NO;}
  }});
 });
}
__attribute__((visibility("default"))) void SJOpticalStart(void){@synchronized(lock){generation++;active=YES;lastSeen=0;lastFrame=0;serial=0;}}
__attribute__((visibility("default"))) void SJOpticalStop(void){@synchronized(lock){generation++;active=NO;lastSeen=0;}}
__attribute__((visibility("default"))) int SJOpticalPoll(float *out){schedule();@synchronized(lock){if(!out||!active||!lastSeen)return 0;double age=CACurrentMediaTime()-lastSeen;if(age<0||age>.75)return 0;memcpy(out,value,8*sizeof(float));out[8]=(float)age;return (int)serial;}}
